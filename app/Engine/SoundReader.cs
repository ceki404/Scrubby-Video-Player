using FFmpeg.AutoGen;
using static FFmpeg.AutoGen.ffmpeg;

namespace FramePlayer.Engine;

/// Reads the sound track of one file as an endless, gap-free row of stereo samples that starts exactly at
/// the time asked for: silence stands in wherever the file has no sound (before it starts, in gaps, after
/// it ends). Reads the file a little at a time. Used by one thread at a time.
sealed unsafe class SoundReader : IDisposable
{
    static readonly double[] SeekBack = [0.3, 3, 15]; // seconds: decoders need a run-up, some containers land late
    const int ProbePackets = 50; // a track that gives no sound from this many packets is not decodable

    AVFormatContext* _format;
    AVCodecContext* _codec;
    AVPacket* _packet;
    AVFrame* _frame;
    SwrContext* _converter;
    int _stream;
    bool _packetHeld, _ended;

    // Positions count output samples from the time asked for.
    double _origin;
    int _rate = 48000;
    long _position;      // of the next sample Read delivers
    long _next;          // where the converter's next output belongs, NoPosition after a seek
    float[] _block = []; // the last decoded piece, interleaved stereo
    long _blockAt;
    int _blockStart, _blockCount;
    const long NoPosition = long.MinValue;
    // what the converter was made for
    AVChannelLayout _inLayout;
    int _inFormat, _inRate, _madeForRate;

    public string Description { get; private set; } = "";
    /// Number of the track in the file.
    public int Stream => _stream;

    /// The first sound track FFmpeg can really decode, or null if there is none.
    public static SoundReader? Open(string path)
    {
        var reader = new SoundReader();
        if (reader.Find(path)) return reader;
        reader.Dispose();
        return null;
    }

    bool Find(string path)
    {
        fixed (AVFormatContext** f = &_format)
            if (avformat_open_input(f, path, null, null) < 0) return false;
        avformat_find_stream_info(_format, null);
        _packet = av_packet_alloc();
        _frame = av_frame_alloc();
        for (_stream = 0; _stream < _format->nb_streams; _stream++)
        {
            AVCodecParameters* par = _format->streams[_stream]->codecpar;
            if (par->codec_type != AVMediaType.AVMEDIA_TYPE_AUDIO) continue;
            for (int i = 0; i < _format->nb_streams; i++)
                _format->streams[i]->discard = i == _stream ? AVDiscard.AVDISCARD_DEFAULT : AVDiscard.AVDISCARD_ALL;
            if (!OpenCodec(par)) continue;
            Seek(0, _rate);
            if (!Decode(ProbePackets)) continue;
            Description = $"stream {_stream}, {avcodec_get_name(par->codec_id)}, {_codec->sample_rate} Hz, {_codec->ch_layout.nb_channels} channels";
            return true;
        }
        return false;
    }

    bool OpenCodec(AVCodecParameters* par)
    {
        fixed (AVCodecContext** c = &_codec) avcodec_free_context(c);
        AVCodec* codec = avcodec_find_decoder(par->codec_id);
        if (codec == null) return false;
        _codec = avcodec_alloc_context3(codec);
        if (avcodec_parameters_to_context(_codec, par) < 0) return false;
        _codec->pkt_timebase = _format->streams[_stream]->time_base;
        return avcodec_open2(_codec, codec, null) >= 0;
    }

    double TimeBase => av_q2d(_format->streams[_stream]->time_base);

    /// The next sample delivered is the one at this time (seconds on the file's own clock).
    public void Seek(double time, int rate)
    {
        (_origin, _rate, _position, _next, _blockCount, _ended) = (time, rate, 0, NoPosition, 0, false);
        foreach (double back in SeekBack)
            if (av_seek_frame(_format, _stream, (long)((time - back) / TimeBase), AVSEEK_FLAG_BACKWARD) >= 0
                && NextPacket() && _packet->pts != AV_NOPTS_VALUE && _packet->pts * TimeBase <= time - back / 2) return;
        long start = _format->streams[_stream]->start_time;
        if (start == AV_NOPTS_VALUE) start = 0;
        // The very first packet can lie before the start time; without it the first 10 ms would be missing.
        if (av_seek_frame(_format, _stream, start - (long)(1 / TimeBase), 0) < 0)
            avformat_seek_file(_format, _stream, long.MinValue, start, long.MaxValue, 0);
        avcodec_flush_buffers(_codec);
        _packetHeld = false;
    }

    /// Read ahead the first packet after a seek; Decode uses it.
    bool NextPacket()
    {
        avcodec_flush_buffers(_codec);
        return _packetHeld = ReadPacket();
    }

    bool ReadPacket()
    {
        do
        {
            av_packet_unref(_packet);
            if (av_read_frame(_format, _packet) < 0) return false; // the end, or a file that cannot be read any more
        } while (_packet->stream_index != _stream);
        return true;
    }

    /// Fill the buffer (interleaved left, right) with what comes next.
    public void Read(Span<float> stereo)
    {
        while (stereo.Length > 0)
        {
            int room = stereo.Length / 2, count;
            if (_blockCount == 0 && !_ended) { _ended = !Decode(int.MaxValue); continue; }
            long ahead = _blockCount == 0 ? long.MaxValue : _blockAt - _position;
            if (ahead > 0) // nothing for this moment
            {
                count = (int)Math.Min(ahead, room);
                stereo[..(count * 2)].Clear();
            }
            else
            {
                int skip = (int)Math.Min(-ahead, _blockCount); // before the time asked for, or overlapping the piece before
                count = Math.Min(_blockCount - skip, room);
                _block.AsSpan((_blockStart + skip) * 2, count * 2).CopyTo(stereo);
                _blockStart += skip + count;
                _blockAt += skip + count;
                _blockCount -= skip + count;
            }
            _position += count;
            stereo = stereo[(count * 2)..];
        }
    }

    /// Decode the next piece into _block. False if there is no more.
    bool Decode(int maxPackets)
    {
        bool drained = false;
        while (true)
        {
            int r = avcodec_receive_frame(_codec, _frame);
            if (r == 0)
            {
                if (Convert()) return true;
                continue;
            }
            if (r == AVERROR_EOF || drained || maxPackets-- == 0) return false;
            // Anything else (more data needed, a damaged piece): carry on with the next packet.
            bool more = _packetHeld || ReadPacket();
            _packetHeld = false;
            avcodec_send_packet(_codec, more ? _packet : null);
            drained = !more;
        }
    }

    bool Convert()
    {
        bool fresh = _converter == null || _madeForRate != _rate || _inFormat != _frame->format || _inRate != _frame->sample_rate || !SameLayout();
        if (fresh) MakeConverter();
        if (_converter == null) return false; // a channel layout FFmpeg cannot mix down

        bool first = _next == NoPosition;
        long at = first ? 0 : fresh ? _next : _next + swr_get_delay(_converter, _rate);
        long pts = _frame->best_effort_timestamp;
        if (pts != AV_NOPTS_VALUE)
        {
            long says = (long)Math.Round((pts * TimeBase - _origin) * _rate);
            // Coarse timestamps wobble by a millisecond; only a real gap or overlap starts afresh.
            if (first || Math.Abs(says - at) > _rate / 50) (at, fresh) = (says, true);
        }
        if (first || fresh) { swr_close(_converter); swr_init(_converter); _next = at; }

        int most = swr_get_out_samples(_converter, _frame->nb_samples);
        if (_block.Length < most * 2) _block = new float[most * 2];
        int made;
        fixed (float* p = _block)
        {
            byte* o = (byte*)p;
            made = swr_convert(_converter, &o, most, _frame->extended_data, _frame->nb_samples);
        }
        if (made <= 0) return false;
        (_blockStart, _blockAt, _blockCount) = (0, _next, made);
        _next += made;
        return true;
    }

    bool SameLayout() { fixed (AVChannelLayout* mine = &_inLayout) return av_channel_layout_compare(mine, &_frame->ch_layout) == 0; }

    void MakeConverter()
    {
        FreeConverter();
        (_inFormat, _inRate, _madeForRate) = (_frame->format, _frame->sample_rate, _rate);
        fixed (AVChannelLayout* mine = &_inLayout) av_channel_layout_copy(mine, &_frame->ch_layout);
        AVChannelLayout stereo, from = _frame->ch_layout;
        av_channel_layout_default(&stereo, 2);
        if (from.order == AVChannelOrder.AV_CHANNEL_ORDER_UNSPEC) av_channel_layout_default(&from, from.nb_channels);
        fixed (SwrContext** s = &_converter)
            swr_alloc_set_opts2(s, &stereo, AVSampleFormat.AV_SAMPLE_FMT_FLT, _rate, &from, (AVSampleFormat)_inFormat, _inRate, 0, null);
        av_opt_set_double(_converter, "rematrix_maxval", 1, 0); // mixing 5.1 down must not overshoot full scale
    }

    void FreeConverter() { fixed (SwrContext** s = &_converter) swr_free(s); }

    public void Dispose()
    {
        FreeConverter();
        fixed (AVChannelLayout* l = &_inLayout) av_channel_layout_uninit(l);
        fixed (AVFrame** f = &_frame) av_frame_free(f);
        fixed (AVPacket** p = &_packet) av_packet_free(p);
        fixed (AVCodecContext** c = &_codec) avcodec_free_context(c);
        fixed (AVFormatContext** f = &_format) avformat_close_input(f);
    }
}
