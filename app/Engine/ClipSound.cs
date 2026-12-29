using FFmpeg.AutoGen;
using static FFmpeg.AutoGen.ffmpeg;

namespace FramePlayer.Engine;

/// The sound of a clip: the stretch of the track the player plays (see SoundReader) that belongs to the
/// clip's frames. AAC sound is copied as it is, packet by packet; anything else is decoded and made into
/// AAC (stereo, as the player plays it). Times stay exact either way: a copied packet keeps its own time, so
/// the sound may begin or end up to one packet (about 21 ms) outside the frames, but never shifts.
sealed unsafe class ClipSound : IDisposable
{
    const int BitRate = 256_000; // FFmpeg's own AAC encoder, stereo: well above where it stops being audible
    static readonly int[] AacRates = [96000, 88200, 64000, 48000, 44100, 32000, 24000, 22050, 16000, 12000, 11025, 8000, 7350];

    readonly AVFormatContext* _output;
    readonly int _outputStream;
    AVPacket* _packet;

    // copying
    AVFormatContext* _input;
    readonly int _inputStream;
    readonly long _from, _to; // in the input track's time base
    bool _held, _ended;

    // making AAC afresh
    SoundReader? _reader;
    AVCodecContext* _encoder;
    AVFrame* _frame;
    float[] _samples = [];
    readonly int _rate;
    readonly long _total;
    long _made;

    public readonly string Description;

    /// Adds the sound track to the output (before its header is written), or returns null if the file has
    /// no sound FFmpeg can decode. start and end: the clip's stretch in seconds on the file's own clock.
    public static ClipSound? Open(string source, AVFormatContext* output, double start, double end)
    {
        SoundReader? reader = SoundReader.Open(source);
        if (reader == null) return null;
        try { return new ClipSound(source, reader, output, start, end); }
        catch { reader.Dispose(); throw; }
    }

    ClipSound(string source, SoundReader reader, AVFormatContext* output, double start, double end)
    {
        _output = output;
        _inputStream = reader.Stream;
        try
        {
            fixed (AVFormatContext** f = &_input)
                PlayerException.Check(avformat_open_input(f, source, null, null), "opening the sound");
            avformat_find_stream_info(_input, null);
            AVStream* from = _input->streams[_inputStream];
            AVCodecParameters* par = from->codecpar;
            _packet = av_packet_alloc();
            AVStream* to = avformat_new_stream(output, null);
            _outputStream = to->index;

            // mp4 wants AAC with its settings in the header; AAC from a transport stream has none there.
            if (par->codec_id == AVCodecID.AV_CODEC_ID_AAC && par->extradata_size > 0)
            {
                reader.Dispose();
                for (int i = 0; i < _input->nb_streams; i++)
                    _input->streams[i]->discard = i == _inputStream ? AVDiscard.AVDISCARD_DEFAULT : AVDiscard.AVDISCARD_ALL;
                PlayerException.Check(avcodec_parameters_copy(to->codecpar, par), "copying the sound format");
                to->codecpar->codec_tag = 0;
                to->time_base = from->time_base;
                double tick = av_q2d(from->time_base);
                (_from, _to) = ((long)Math.Round(start / tick), (long)Math.Round(end / tick));
                SeekInput();
                Description = $"copied ({reader.Description})";
                return;
            }

            _reader = reader;
            _rate = AacRates.Contains(par->sample_rate) ? par->sample_rate : 48000;
            fixed (AVFormatContext** f = &_input) avformat_close_input(f);
            AVCodec* codec = avcodec_find_encoder_by_name("aac");
            if (codec == null) throw new PlayerException("FFmpeg's AAC encoder is missing, so the sound cannot be saved.");
            _encoder = avcodec_alloc_context3(codec);
            _encoder->sample_fmt = AVSampleFormat.AV_SAMPLE_FMT_FLTP;
            _encoder->sample_rate = _rate;
            av_channel_layout_default(&_encoder->ch_layout, 2);
            _encoder->bit_rate = BitRate;
            _encoder->time_base = new AVRational { num = 1, den = _rate };
            _encoder->flags |= AV_CODEC_FLAG_GLOBAL_HEADER;
            PlayerException.Check(avcodec_open2(_encoder, codec, null), "opening the AAC encoder");
            PlayerException.Check(avcodec_parameters_from_context(to->codecpar, _encoder), "the sound format");
            to->time_base = _encoder->time_base;
            _frame = av_frame_alloc();
            _samples = new float[_encoder->frame_size * 2];
            _total = (long)Math.Round((end - start) * _rate);
            reader.Seek(start, _rate);
            Description = $"made into AAC stereo {_rate} Hz ({reader.Description})";
        }
        catch { Dispose(); throw; }
    }

    AVStream* Output => _output->streams[_outputStream];

    /// Write the sound that begins before this moment (seconds from the clip's start).
    public void WriteUpTo(double seconds)
    {
        if (_reader == null) { CopyUpTo(seconds); return; }
        long want = seconds >= double.MaxValue ? _total : Math.Min(_total, (long)(seconds * _rate) + _encoder->frame_size);
        while (_made < want) Encode((int)Math.Min(_encoder->frame_size, _total - _made));
    }

    /// Write whatever is left. Must be called before the output is closed.
    public void Finish()
    {
        WriteUpTo(double.MaxValue);
        if (_reader == null) return;
        PlayerException.Check(avcodec_send_frame(_encoder, null), "finishing the sound");
        Drain();
    }

    // ---- copying ----

    /// Land on a packet that begins at or before the clip's start.
    void SeekInput()
    {
        AVStream* from = _input->streams[_inputStream];
        long back = (long)(1 / av_q2d(from->time_base)); // a second of run-up costs nothing here
        if (av_seek_frame(_input, _inputStream, _from - back, AVSEEK_FLAG_BACKWARD) >= 0 && NextPacket() && Time <= _from) return;
        // Landed late, or the container cannot seek there: read from the very start.
        av_packet_unref(_packet);
        avformat_seek_file(_input, -1, long.MinValue, long.MinValue, long.MaxValue, 0);
        _held = _ended = false;
    }

    long Time => _packet->pts != AV_NOPTS_VALUE ? _packet->pts : _packet->dts;

    bool NextPacket()
    {
        do
        {
            av_packet_unref(_packet);
            if (av_read_frame(_input, _packet) < 0) { _ended = true; return _held = false; }
        } while (_packet->stream_index != _inputStream || Time == AV_NOPTS_VALUE);
        return _held = true;
    }

    void CopyUpTo(double seconds)
    {
        AVStream* from = _input->streams[_inputStream];
        long limit = seconds >= double.MaxValue ? long.MaxValue : _from + (long)(seconds / av_q2d(from->time_base));
        while (!_ended && (_held || NextPacket()))
        {
            long time = Time;
            if (time >= _to) { _ended = true; break; }
            if (time >= limit) break; // its turn comes later
            _held = false;
            if (time + Math.Max(1, _packet->duration) <= _from) continue; // wholly before the clip
            long dts = _packet->dts != AV_NOPTS_VALUE ? _packet->dts : time;
            (_packet->pts, _packet->dts, _packet->pos, _packet->stream_index) = (time - _from, dts - _from, -1, _outputStream);
            av_packet_rescale_ts(_packet, from->time_base, Output->time_base);
            PlayerException.Check(av_interleaved_write_frame(_output, _packet), "writing the clip's sound");
        }
    }

    // ---- making AAC afresh ----

    void Encode(int count)
    {
        _reader!.Read(_samples.AsSpan(0, count * 2));
        av_frame_unref(_frame);
        _frame->format = (int)_encoder->sample_fmt;
        _frame->sample_rate = _rate;
        _frame->nb_samples = count;
        PlayerException.Check(av_channel_layout_copy(&_frame->ch_layout, &_encoder->ch_layout), "the sound layout");
        PlayerException.Check(av_frame_get_buffer(_frame, 0), "making room for sound");
        float* left = (float*)_frame->data[0], right = (float*)_frame->data[1];
        for (int i = 0; i < count; i++) (left[i], right[i]) = (_samples[2 * i], _samples[2 * i + 1]);
        _frame->pts = _made;
        _made += count;
        PlayerException.Check(avcodec_send_frame(_encoder, _frame), "encoding the sound");
        Drain();
    }

    void Drain()
    {
        int r;
        while ((r = avcodec_receive_packet(_encoder, _packet)) >= 0)
        {
            av_packet_rescale_ts(_packet, _encoder->time_base, Output->time_base);
            _packet->stream_index = _outputStream;
            PlayerException.Check(av_interleaved_write_frame(_output, _packet), "writing the clip's sound");
        }
        if (r != AVERROR(EAGAIN) && r != AVERROR_EOF) PlayerException.Check(r, "encoding the sound");
    }

    public void Dispose()
    {
        _reader?.Dispose();
        fixed (AVFrame** f = &_frame) av_frame_free(f);
        fixed (AVPacket** p = &_packet) av_packet_free(p);
        fixed (AVCodecContext** c = &_encoder) avcodec_free_context(c);
        fixed (AVFormatContext** f = &_input) avformat_close_input(f);
    }
}
