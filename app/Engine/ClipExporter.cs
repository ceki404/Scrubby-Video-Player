using System.Diagnostics;
using System.IO;
using FFmpeg.AutoGen;
using FramePlayer.Core;
using static FFmpeg.AutoGen.ffmpeg;

namespace FramePlayer.Engine;

/// What to save: frames StartFrame to EndFrame (both included, numbered as the player numbers them) of
/// Source, as the new file Output (an .mp4 that must not exist yet). ExtraQuarterTurns: how far the user has
/// turned the picture clockwise, in steps of 90 degrees; the clip is marked to be shown that way up.
public sealed record ClipRequest(string Source, int StartFrame, int EndFrame, string Output, int ExtraQuarterTurns = 0)
{
    /// Tests: use only this FFmpeg encoder ("none": pretend there is none; "!name": all but that one).
    internal string? OnlyEncoder { get; init; }
    /// Tests: break off with the error of a full disk when this frame is reached.
    internal int FailAtFrame { get; init; } = -1;
}

public enum ClipOutcome { Saved, Cancelled, Failed }

/// Saved: Path is the new file. Failed: Message says why, in words for the user. Nothing is left on disk
/// unless the outcome is Saved.
public sealed record ClipResult(ClipOutcome Outcome, string? Path, string? Message)
{
    /// Failed: set when the folder or the disk is the cause, as for a frame that could not be saved.
    public SaveProblem? Problem { get; init; }
    /// For reports: which encoder made it, what happened to the sound, how many frames in how many seconds.
    public string Encoder { get; init; } = "";
    public string Sound { get; init; } = "";
    public int Frames { get; init; }
    public double Seconds { get; init; }
}

/// Saves a stretch of a video as a new file, exact to the frame: HEVC made by the graphics card's encoder
/// in an .mp4, every frame at its original time, colours and HDR kept, the sound of that stretch kept.
/// Independent of the Player: it opens the source itself (read only) and works on a thread of its own.
public static unsafe class ClipExporter
{
    static readonly Lazy<string?> s_unavailable = new(() =>
    {
        // On a thread of its own: Windows' encoders refuse to start on the interface thread.
        string? answer = null;
        var thread = new Thread(() => answer = ClipEncoder.Pick(ClipPicture.Ordinary, null, out string problem) == null ? problem : null) { IsBackground = true, Name = "clip probe" };
        thread.Start();
        thread.Join();
        return answer;
    });

    /// Null if this PC can save clips, else the reason in words for the user. The first call tries the
    /// encoders and blocks for about 0.2 s (call it early, off the interface thread); later calls answer at once.
    public static string? Unavailable() => s_unavailable.Value;

    /// Returns at once. The task ends when the file is complete, the work was cancelled or it failed; it
    /// never throws. progress gets 0..1. Before the app closes: cancel and wait for the task, or a
    /// half-written temporary file stays behind.
    public static Task<ClipResult> Save(ClipRequest request, IProgress<double>? progress, CancellationToken cancel)
    {
        var done = new TaskCompletionSource<ClipResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() => done.SetResult(Run(request, progress, cancel)))
            { IsBackground = true, Name = "clip", Priority = ThreadPriority.BelowNormal }.Start();
        return done.Task;
    }

    const int DiskFull = unchecked((int)0x80070070); // Windows' ERROR_DISK_FULL as .NET reports it
    const int NoSpace = 28;                          // ENOSPC, the same from FFmpeg

    static ClipResult Run(ClipRequest request, IProgress<double>? progress, CancellationToken cancel)
    {
        var clock = Stopwatch.StartNew();
        string? temporary = null, madeFolder = null;
        try
        {
            string output = Path.GetFullPath(request.Output), folder = Path.GetDirectoryName(output)!;
            if (File.Exists(output) || Directory.Exists(output)) return Failed($"{Path.GetFileName(output)} already exists.");

            using var frames = new ClipFrames(request.Source);
            VideoIndex index = frames.Index;
            (int start, int end) = (request.StartFrame, request.EndFrame);
            if (start < 0 || end >= index.Count || start > end)
                return Failed($"Frames {start} to {end} are not a stretch of this video (it has frames 0 to {index.Count - 1}).");

            AVFrame* picture = frames.NewPicture();
            try
            {
                cancel.ThrowIfCancellationRequested();
                frames.Read(start, picture); // before anything is written: its HDR figures go into the file header
                using var writer = new ClipWriter(frames, request, picture);

                // From here on there is a file. Made by .NET first, so that a folder that cannot be written
                // to is reported in Windows' own words.
                if (!Directory.Exists(folder)) { Directory.CreateDirectory(folder); madeFolder = folder; }
                temporary = Path.Combine(folder, $"{Path.GetFileName(output)}.{Guid.NewGuid().ToString("N")[..8]}.part");
                new FileStream(temporary, FileMode.CreateNew, FileAccess.Write).Dispose();
                writer.Begin(temporary);

                long first = index.PtsOf(start), last = long.MinValue;
                double tick = av_q2d(index.TimeBase), reported = -1;
                for (int frame = start; frame <= end; frame++)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (frame > start) frames.Read(frame, picture);
                    if (frame == request.FailAtFrame) throw new IOException("write error made up by a test", DiskFull);
                    // The frame's own time, counted from the first frame. (Two frames with one time, which
                    // the index allows in files without proper times, are set one tick apart.)
                    long pts = Math.Max(index.PtsOf(frame) - first, last + 1);
                    long next = frame < index.Count - 1 ? index.PtsOf(frame + 1) - first : pts + (frame > 0 ? index.PtsOf(frame) - index.PtsOf(frame - 1) : 1);
                    writer.Write(picture, pts, Math.Max(1, next - pts), pts * tick);
                    last = pts;

                    double fraction = (frame - start + 1.0) / (end - start + 1);
                    if (fraction - reported >= 0.005) progress?.Report(reported = fraction);
                }
                writer.Finish();
                var result = new ClipResult(ClipOutcome.Saved, output, null)
                    { Encoder = writer.Encoder.ToString(), Sound = writer.SoundDescription, Frames = end - start + 1 };
                writer.Dispose(); // closes the file
                for (int attempt = 1; ; attempt++)
                {
                    try { File.Move(temporary, output, overwrite: false); break; }
                    // A virus scanner or indexer may be looking at the new file for a moment (as FrameSaver found).
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 40 && !File.Exists(output)) { Thread.Sleep(50); }
                }
                temporary = madeFolder = null;
                progress?.Report(1);
                return result with { Seconds = clock.Elapsed.TotalSeconds };
            }
            finally { av_frame_free(&picture); }
        }
        catch (OperationCanceledException) { return new ClipResult(ClipOutcome.Cancelled, null, null); }
        catch (PlayerException e)
        {
            return Failed(e.Message) with { Problem = e.Code == AVERROR(NoSpace) ? SaveTarget.Describe(new IOException(e.Message, DiskFull)) : null };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            SaveProblem problem = SaveTarget.Describe(e);
            // Known only by Windows' own words, or about the file and not its folder.
            bool other = problem.Failure == SaveFailure.Other || problem.Failure == SaveFailure.FolderUnreachable && Directory.Exists(Path.GetDirectoryName(request.Output));
            return Failed(e.Message) with { Problem = other ? null : problem };
        }
        catch (Exception e) { return Failed(e.Message); }
        finally
        {
            // Nothing stays behind unless the clip is complete.
            try
            {
                if (temporary != null) File.Delete(temporary);
                if (madeFolder != null && !Directory.EnumerateFileSystemEntries(madeFolder).Any()) Directory.Delete(madeFolder);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        static ClipResult Failed(string message) => new(ClipOutcome.Failed, null, message);
    }
}

/// The new file while it is being written: the video encoder, the sound, and the mp4 around them.
sealed unsafe class ClipWriter : IDisposable
{
    // The same figures exist per picture (for the encoder) and per file (for the mp4 header).
    static readonly (AVFrameSideDataType Picture, AVPacketSideDataType File)[] HdrKinds =
    [
        (AVFrameSideDataType.AV_FRAME_DATA_MASTERING_DISPLAY_METADATA, AVPacketSideDataType.AV_PKT_DATA_MASTERING_DISPLAY_METADATA),
        (AVFrameSideDataType.AV_FRAME_DATA_CONTENT_LIGHT_LEVEL, AVPacketSideDataType.AV_PKT_DATA_CONTENT_LIGHT_LEVEL),
        (AVFrameSideDataType.AV_FRAME_DATA_AMBIENT_VIEWING_ENVIRONMENT, AVPacketSideDataType.AV_PKT_DATA_AMBIENT_VIEWING_ENVIRONMENT),
    ];

    readonly ClipFrames _frames;
    readonly ClipRequest _request;
    readonly List<(AVFrameSideDataType Picture, AVPacketSideDataType File, byte[] Data)> _hdr = [];
    readonly Dictionary<long, long> _durations = []; // by pts, until the frame comes back from the encoder
    readonly AVRational _shape;
    AVCodecContext* _encoder;
    AVBSFContext* _tags; // writes the colour description into the stream itself, whatever the encoder put there
    AVFormatContext* _output;
    AVPacket* _packet;
    ClipSound? _sound;
    int _video;

    public readonly ClipEncoder Encoder;
    public string SoundDescription => _sound?.Description ?? "none";

    /// Chooses and opens the encoder; throws a PlayerException in words for the user if there is none.
    /// first: the clip's first picture as it came from the decoder.
    public ClipWriter(ClipFrames frames, ClipRequest request, AVFrame* first)
    {
        (_frames, _request) = (frames, request);
        VideoIndex index = frames.Index;

        // What the file itself says about its pictures; the decoder's word where the file is silent.
        AVFormatContext* source = VideoIndex.OpenInput(index.Path, out int stream);
        try
        {
            AVStream* st = source->streams[stream];
            _shape = av_guess_sample_aspect_ratio(source, st, null);
            if (_shape.num <= 0 || _shape.den <= 0) _shape = new AVRational { num = 1, den = 1 };
            foreach (var (inPicture, inFile) in HdrKinds)
            {
                AVPacketSideData* file = av_packet_side_data_get(st->codecpar->coded_side_data, st->codecpar->nb_coded_side_data, inFile);
                AVFrameSideData* decoded = av_frame_get_side_data(first, inPicture);
                if (file != null) _hdr.Add((inPicture, inFile, new ReadOnlySpan<byte>(file->data, (int)file->size).ToArray()));
                else if (decoded != null) _hdr.Add((inPicture, inFile, new ReadOnlySpan<byte>(decoded->data, (int)decoded->size).ToArray()));
            }
        }
        finally { avformat_close_input(&source); }

        var picture = new ClipPicture(frames.Width, frames.Height, index.TenBit, index.TimeBase, index.Fps,
            index.Primaries, index.Transfer, index.Matrix, index.FullRange, index.ChromaLocation, _shape);
        Encoder = ClipEncoder.Pick(picture, request.OnlyEncoder, out string problem) ?? throw new PlayerException(problem);
        _encoder = Encoder.Open(picture);
        if (_encoder == null) throw new PlayerException($"The {Encoder.Name} video encoder stopped working.");
        _tags = OpenTags(_encoder, picture);
    }

    /// Not every encoder writes all of the colour description it is given (none writes where the colour
    /// samples sit), and three of the four cannot be tried on the PC this was built on. FFmpeg's own filter
    /// for HEVC headers sets the fields afterwards, the same way for every encoder. Null if it is missing.
    static AVBSFContext* OpenTags(AVCodecContext* encoder, in ClipPicture picture)
    {
        AVBitStreamFilter* filter = av_bsf_get_by_name("hevc_metadata");
        AVBSFContext* tags = null;
        if (filter == null || av_bsf_alloc(filter, &tags) < 0) return null;
        avcodec_parameters_from_context(tags->par_in, encoder);
        tags->time_base_in = encoder->time_base;
        av_opt_set_int(tags->priv_data, "colour_primaries", (int)picture.Primaries, 0);
        av_opt_set_int(tags->priv_data, "transfer_characteristics", (int)picture.Transfer, 0);
        av_opt_set_int(tags->priv_data, "matrix_coefficients", (int)picture.Matrix, 0);
        av_opt_set_int(tags->priv_data, "video_full_range_flag", picture.FullRange ? 1 : 0, 0);
        // FFmpeg numbers the positions from 1 (0 = not said), the HEVC header from 0.
        if (picture.ChromaLocation != AVChromaLocation.AVCHROMA_LOC_UNSPECIFIED)
            av_opt_set_int(tags->priv_data, "chroma_sample_loc_type", (int)picture.ChromaLocation - 1, 0);
        if (av_bsf_init(tags) < 0) av_bsf_free(&tags);
        return tags;
    }

    /// Start the file: tracks, header.
    public void Begin(string path)
    {
        VideoIndex index = _frames.Index;
        fixed (AVFormatContext** o = &_output)
            PlayerException.Check(avformat_alloc_output_context2(o, null, "mp4", path), "setting up the mp4 file");
        _packet = av_packet_alloc();

        AVStream* video = avformat_new_stream(_output, null);
        _video = video->index;
        AVCodecParameters* par = video->codecpar;
        PlayerException.Check(avcodec_parameters_from_context(par, _encoder), "the video format");
        if (_tags != null) PlayerException.Check(avcodec_parameters_copy(par, _tags->par_out), "the video format"); // the corrected stream headers
        (par->color_primaries, par->color_trc, par->color_space, par->color_range, par->chroma_location) =
            (_encoder->color_primaries, _encoder->color_trc, _encoder->colorspace, _encoder->color_range, _encoder->chroma_sample_location);
        par->codec_tag = 'h' | 'v' << 8 | 'c' << 16 | (uint)'1' << 24; // "hvc1": the form Apple's software opens
        video->time_base = _encoder->time_base;
        video->avg_frame_rate = _encoder->framerate;
        video->sample_aspect_ratio = _shape;

        // Which way up: the file's own rotation plus the user's, as a mark on the track; the pixels stay as stored.
        int turned = ((index.RotationCw + _request.ExtraQuarterTurns * 90) % 360 + 360) % 360;
        if (turned != 0)
        {
            AVPacketSideData* matrix = av_packet_side_data_new(&par->coded_side_data, &par->nb_coded_side_data,
                AVPacketSideDataType.AV_PKT_DATA_DISPLAYMATRIX, (ulong)sizeof(int_array9), 0);
            if (matrix == null) throw new PlayerException("Out of memory while setting up the clip.");
            av_display_rotation_set(ref *(int_array9*)matrix->data, turned); // clockwise here, though FFmpeg reads it back counter-clockwise
        }
        foreach (var (_, inFile, data) in _hdr)
        {
            AVPacketSideData* side = av_packet_side_data_new(&par->coded_side_data, &par->nb_coded_side_data, inFile, (ulong)data.Length, 0);
            if (side == null) throw new PlayerException("Out of memory while setting up the clip.");
            data.CopyTo(new Span<byte>(side->data, data.Length));
        }

        double tick = av_q2d(index.TimeBase), start = index.PtsOf(_request.StartFrame) * tick;
        int end = _request.EndFrame;
        double afterEnd = end < index.Count - 1 ? index.TimeOf(end + 1) : index.TimeOf(end) + (end > 0 ? index.TimeOf(end) - index.TimeOf(end - 1) : 1 / index.Fps);
        _sound = ClipSound.Open(index.Path, _output, start, afterEnd);

        PlayerException.Check(avio_open(&_output->pb, path, AVIO_FLAG_WRITE), "opening the new file");
        PlayerException.Check(avformat_write_header(_output, null), "starting the mp4 file");
    }

    /// One picture, at this time (in the source's time base, from the clip's start) for this long.
    public void Write(AVFrame* picture, long pts, long duration, double seconds)
    {
        foreach (var (inPicture, _, data) in _hdr)
        {
            av_frame_remove_side_data(picture, inPicture);
            AVFrameSideData* side = av_frame_new_side_data(picture, inPicture, (ulong)data.Length);
            if (side != null) data.CopyTo(new Span<byte>(side->data, data.Length));
        }
        (picture->pts, picture->duration, picture->pict_type, picture->flags) = (pts, duration, AVPictureType.AV_PICTURE_TYPE_NONE, 0);
        (picture->color_primaries, picture->color_trc, picture->colorspace, picture->color_range, picture->chroma_location, picture->sample_aspect_ratio) =
            (_encoder->color_primaries, _encoder->color_trc, _encoder->colorspace, _encoder->color_range, _encoder->chroma_sample_location, _shape);
        _durations[pts] = duration;
        PlayerException.Check(avcodec_send_frame(_encoder, picture), "encoding a picture");
        Drain();
        _sound?.WriteUpTo(seconds); // keeps sound and picture side by side in the file
    }

    public void Finish()
    {
        PlayerException.Check(avcodec_send_frame(_encoder, null), "finishing the video");
        Drain();
        if (_tags != null)
        {
            PlayerException.Check(av_bsf_send_packet(_tags, null), "finishing the video");
            WriteTagged();
        }
        _sound?.Finish();
        PlayerException.Check(av_write_trailer(_output), "finishing the mp4 file");
        PlayerException.Check(avio_closep(&_output->pb), "closing the new file");
    }

    void Drain()
    {
        int r;
        while ((r = avcodec_receive_packet(_encoder, _packet)) >= 0)
        {
            if (_durations.Remove(_packet->pts, out long duration)) _packet->duration = duration;
            if (_tags == null) { WritePacket(); continue; }
            PlayerException.Check(av_bsf_send_packet(_tags, _packet), "writing the clip");
            WriteTagged();
        }
        if (r != AVERROR(EAGAIN) && r != AVERROR_EOF) PlayerException.Check(r, "encoding a picture");
    }

    void WriteTagged()
    {
        int r;
        while ((r = av_bsf_receive_packet(_tags, _packet)) >= 0) WritePacket();
        if (r != AVERROR(EAGAIN) && r != AVERROR_EOF) PlayerException.Check(r, "writing the clip");
    }

    void WritePacket()
    {
        AVStream* video = _output->streams[_video];
        av_packet_rescale_ts(_packet, _encoder->time_base, video->time_base); // exact: mp4 only ever refines the time base
        _packet->stream_index = _video;
        PlayerException.Check(av_interleaved_write_frame(_output, _packet), "writing the clip");
    }

    public void Dispose()
    {
        _sound?.Dispose();
        _sound = null;
        fixed (AVPacket** p = &_packet) av_packet_free(p);
        fixed (AVCodecContext** c = &_encoder) avcodec_free_context(c);
        fixed (AVBSFContext** t = &_tags) av_bsf_free(t);
        if (_output != null)
        {
            if (_output->pb != null) avio_closep(&_output->pb);
            avformat_free_context(_output);
            _output = null;
        }
    }
}
