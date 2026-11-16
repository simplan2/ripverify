using System.Runtime.InteropServices;
using FFmpeg.AutoGen;
using Serilog;

namespace RipVerify.Infrastructure.Audio;

public sealed class FfmpegPcmReader
{
    private const string NativeFormatLibrary = "avformat-63.dll";
    private const int AverrorEagain = -11;
    private static readonly object InitializationLock = new();
    private static bool _initialized;

    public Task<float[]?> ReadMono44100Async(string audioFilePath, CancellationToken cancellationToken)
        => ReadMonoAsync(audioFilePath, 44100, cancellationToken);

    public async Task<float[]?> ReadMonoAsync(string audioFilePath, int sampleRate, CancellationToken cancellationToken)
    {
        if (sampleRate <= 0)
        {
            sampleRate = 44100;
        }

        var bytes = await DecodeAsync(
            audioFilePath,
            sampleRate,
            channels: 1,
            AVSampleFormat.AV_SAMPLE_FMT_FLT,
            cancellationToken).ConfigureAwait(false);

        if (bytes is null || bytes.Length == 0)
        {
            return bytes is null ? null : Array.Empty<float>();
        }

        var samples = new float[bytes.Length / sizeof(float)];
        Buffer.BlockCopy(bytes, 0, samples, 0, samples.Length * sizeof(float));
        return samples;
    }

    public Task<byte[]?> ReadStereo44100S16Async(string audioFilePath, CancellationToken cancellationToken)
        => DecodeAsync(
            audioFilePath,
            44100,
            channels: 2,
            AVSampleFormat.AV_SAMPLE_FMT_S16,
            cancellationToken);

    private async Task<byte[]?> DecodeAsync(
        string audioFilePath,
        int sampleRate,
        int channels,
        AVSampleFormat sampleFormat,
        CancellationToken cancellationToken)
    {
        if (!EnsureInitialized())
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(audioFilePath) || !File.Exists(audioFilePath))
        {
            Log.Warning("Audio file not found for PCM decoding: {AudioFilePath}", audioFilePath);
            return null;
        }

        try
        {
            return await Task.Run(() =>
            {
                unsafe
                {
                AVFormatContext* formatContext = null;
            AVCodecContext* codecContext = null;
            AVPacket* packet = null;
            AVFrame* frame = null;
            SwrContext* swrContext = null;
            AVChannelLayout outputLayout;
            ffmpeg.av_channel_layout_default(&outputLayout, channels);

            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                var openResult = ffmpeg.avformat_open_input(&formatContext, audioFilePath, null, null);
                if (openResult < 0)
                {
                    Log.Warning(
                        "FFmpeg could not open {AudioFilePath}: {Error}",
                        audioFilePath,
                        ErrorString(openResult));
                    return null;
                }

                var streamInfoResult = ffmpeg.avformat_find_stream_info(formatContext, null);
                if (streamInfoResult < 0)
                {
                    Log.Warning(
                        "FFmpeg could not read stream information for {AudioFilePath}: {Error}",
                        audioFilePath,
                        ErrorString(streamInfoResult));
                    return null;
                }

                var audioStreamIndex = ffmpeg.av_find_best_stream(
                    formatContext,
                    AVMediaType.AVMEDIA_TYPE_AUDIO,
                    -1,
                    -1,
                    null,
                    0);
                if (audioStreamIndex < 0)
                {
                    Log.Warning(
                        "FFmpeg found no audio stream in {AudioFilePath}: {Error}",
                        audioFilePath,
                        ErrorString(audioStreamIndex));
                    return null;
                }

                var stream = formatContext->streams[audioStreamIndex];
                var codecParameters = stream->codecpar;
                var codec = ffmpeg.avcodec_find_decoder(codecParameters->codec_id);
                if (codec == null)
                {
                    Log.Warning(
                        "FFmpeg has no decoder for codec {CodecId} in {AudioFilePath}",
                        codecParameters->codec_id,
                        audioFilePath);
                    return null;
                }

                codecContext = ffmpeg.avcodec_alloc_context3(codec);
                if (codecContext == null)
                {
                    Log.Warning("FFmpeg could not allocate a decoder context for {AudioFilePath}", audioFilePath);
                    return null;
                }

                var parametersResult = ffmpeg.avcodec_parameters_to_context(codecContext, codecParameters);
                if (parametersResult < 0)
                {
                    Log.Warning(
                        "FFmpeg could not copy decoder parameters for {AudioFilePath}: {Error}",
                        audioFilePath,
                        ErrorString(parametersResult));
                    return null;
                }

                var openCodecResult = ffmpeg.avcodec_open2(codecContext, codec, null);
                if (openCodecResult < 0)
                {
                    Log.Warning(
                        "FFmpeg could not open decoder for {AudioFilePath}: {Error}",
                        audioFilePath,
                        ErrorString(openCodecResult));
                    return null;
                }

                if (codecContext->ch_layout.nb_channels == 0)
                {
                    var inputChannels = codecParameters->ch_layout.nb_channels > 0
                        ? codecParameters->ch_layout.nb_channels
                        : 2;
                    ffmpeg.av_channel_layout_default(&codecContext->ch_layout, inputChannels);
                }

                var inputSampleRate = codecContext->sample_rate > 0
                    ? codecContext->sample_rate
                    : codecParameters->sample_rate;

                var swrAllocResult = ffmpeg.swr_alloc_set_opts2(
                    &swrContext,
                    &outputLayout,
                    sampleFormat,
                    sampleRate,
                    &codecContext->ch_layout,
                    codecContext->sample_fmt,
                    inputSampleRate,
                    0,
                    null);
                if (swrAllocResult < 0 || swrContext == null)
                {
                    Log.Warning(
                        "FFmpeg could not create the resampler for {AudioFilePath}: {Error}",
                        audioFilePath,
                        ErrorString(swrAllocResult));
                    return null;
                }

                var swrInitResult = ffmpeg.swr_init(swrContext);
                if (swrInitResult < 0)
                {
                    Log.Warning(
                        "FFmpeg could not initialize the resampler for {AudioFilePath}: {Error}",
                        audioFilePath,
                        ErrorString(swrInitResult));
                    return null;
                }

                packet = ffmpeg.av_packet_alloc();
                frame = ffmpeg.av_frame_alloc();
                if (packet == null || frame == null)
                {
                    Log.Warning("FFmpeg could not allocate decode buffers for {AudioFilePath}", audioFilePath);
                    return null;
                }

                using var output = new MemoryStream();
                var bytesPerSample = ffmpeg.av_get_bytes_per_sample(sampleFormat);
                var bytesPerFrame = bytesPerSample * channels;

                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var readResult = ffmpeg.av_read_frame(formatContext, packet);
                    if (readResult < 0)
                    {
                        break;
                    }

                    if (packet->stream_index == audioStreamIndex)
                    {
                        var sendResult = ffmpeg.avcodec_send_packet(codecContext, packet);
                        if (sendResult < 0 && sendResult != AverrorEagain)
                        {
                            Log.Warning(
                                "FFmpeg failed sending a packet for {AudioFilePath}: {Error}",
                                audioFilePath,
                                ErrorString(sendResult));
                            ffmpeg.av_packet_unref(packet);
                            return null;
                        }

                        if (!DrainFrames(
                                codecContext,
                                frame,
                                swrContext,
                                sampleFormat,
                                channels,
                                bytesPerFrame,
                                output,
                                cancellationToken))
                        {
                            ffmpeg.av_packet_unref(packet);
                            return null;
                        }
                    }

                    ffmpeg.av_packet_unref(packet);
                }

                var flushResult = ffmpeg.avcodec_send_packet(codecContext, null);
                if (flushResult < 0 && flushResult != ffmpeg.AVERROR_EOF)
                {
                    Log.Warning(
                        "FFmpeg failed flushing decoder for {AudioFilePath}: {Error}",
                        audioFilePath,
                        ErrorString(flushResult));
                    return null;
                }

                if (!DrainFrames(
                        codecContext,
                        frame,
                        swrContext,
                        sampleFormat,
                        channels,
                        bytesPerFrame,
                        output,
                        cancellationToken))
                {
                    return null;
                }

                FlushResampler(
                    swrContext,
                    sampleFormat,
                    channels,
                    bytesPerFrame,
                    output,
                    cancellationToken);

                var bytes = output.ToArray();
                Log.Debug(
                    "FFmpeg decoded PCM in-process: AudioFilePath={AudioFilePath} SampleRate={SampleRate} Channels={Channels} Bytes={Bytes}",
                    audioFilePath,
                    sampleRate,
                    channels,
                    bytes.Length);
                return bytes;
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Failed to decode PCM in-process for {AudioFilePath}", audioFilePath);
                return null;
            }
            finally
            {
                if (swrContext != null)
                {
                    ffmpeg.swr_free(&swrContext);
                }

                if (frame != null)
                {
                    ffmpeg.av_frame_free(&frame);
                }

                if (packet != null)
                {
                    ffmpeg.av_packet_free(&packet);
                }

                if (codecContext != null)
                {
                    ffmpeg.avcodec_free_context(&codecContext);
                }

                if (formatContext != null)
                {
                    ffmpeg.avformat_close_input(&formatContext);
                }

                ffmpeg.av_channel_layout_uninit(&outputLayout);
            }
                }
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    private static unsafe bool DrainFrames(
        AVCodecContext* codecContext,
        AVFrame* frame,
        SwrContext* swrContext,
        AVSampleFormat sampleFormat,
        int channels,
        int bytesPerFrame,
        MemoryStream output,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var receiveResult = ffmpeg.avcodec_receive_frame(codecContext, frame);
            if (receiveResult == ffmpeg.AVERROR_EOF || receiveResult == AverrorEagain)
            {
                return true;
            }

            if (receiveResult < 0)
            {
                Log.Warning(
                    "FFmpeg failed receiving a decoded frame: {Error}",
                    ErrorString(receiveResult));
                return false;
            }

            var capacity = Math.Max(
                frame->nb_samples,
                ffmpeg.swr_get_out_samples(swrContext, frame->nb_samples));
            if (capacity <= 0)
            {
                capacity = frame->nb_samples;
            }

            byte* outBuffer = null;
            var outData = &outBuffer;
            var allocResult = ffmpeg.av_samples_alloc(
                outData,
                null,
                channels,
                capacity,
                sampleFormat,
                0);
            if (allocResult < 0)
            {
                Log.Warning("FFmpeg could not allocate a resampling buffer: {Error}", ErrorString(allocResult));
                return false;
            }

            try
            {
                var converted = ffmpeg.swr_convert(
                    swrContext,
                    outData,
                    capacity,
                    frame->extended_data,
                    frame->nb_samples);
                if (converted < 0)
                {
                    Log.Warning("FFmpeg resampling failed: {Error}", ErrorString(converted));
                    return false;
                }

                if (converted > 0)
                {
                    var byteCount = converted * bytesPerFrame;
                    var managed = new byte[byteCount];
                    Marshal.Copy((IntPtr)outBuffer, managed, 0, byteCount);
                    output.Write(managed, 0, managed.Length);
                }
            }
            finally
            {
                ffmpeg.av_freep((void**)&outBuffer);
                ffmpeg.av_frame_unref(frame);
            }
        }
    }

    private static unsafe void FlushResampler(
        SwrContext* swrContext,
        AVSampleFormat sampleFormat,
        int channels,
        int bytesPerFrame,
        MemoryStream output,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            const int capacity = 4096;
            byte* outBuffer = null;
            var outData = &outBuffer;
            var allocResult = ffmpeg.av_samples_alloc(
                outData,
                null,
                channels,
                capacity,
                sampleFormat,
                0);
            if (allocResult < 0)
            {
                return;
            }

            try
            {
                var converted = ffmpeg.swr_convert(swrContext, outData, capacity, null, 0);
                if (converted <= 0)
                {
                    return;
                }

                var byteCount = converted * bytesPerFrame;
                var managed = new byte[byteCount];
                Marshal.Copy((IntPtr)outBuffer, managed, 0, byteCount);
                output.Write(managed, 0, managed.Length);
            }
            finally
            {
                ffmpeg.av_freep((void**)&outBuffer);
            }
        }
    }

    private static bool EnsureInitialized()
    {
        lock (InitializationLock)
        {
            if (_initialized)
            {
                return true;
            }

            var root = FindNativeRoot();
            if (root is null)
            {
                Log.Error(
                    "Native FFmpeg libraries were not found. Expected {Library} under ffmpeg or build/ffmpeg.",
                    NativeFormatLibrary);
                return false;
            }

            ffmpeg.RootPath = root;
            _initialized = true;
            Log.Information("FFmpeg native libraries loaded from {RootPath}", root);
            return true;
        }
    }

    private static string? FindNativeRoot()
    {
        var configuredRoot = Environment.GetEnvironmentVariable("RIPVERIFY_FFMPEG_ROOT");
        if (!string.IsNullOrWhiteSpace(configuredRoot) &&
            File.Exists(Path.Combine(configuredRoot, NativeFormatLibrary)))
        {
            return configuredRoot;
        }

        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var directory = new DirectoryInfo(start);
            while (directory is not null)
            {
                foreach (var candidate in new[]
                         {
                             Path.Combine(directory.FullName, "ffmpeg"),
                             Path.Combine(directory.FullName, "build", "ffmpeg")
                         })
                {
                    if (File.Exists(Path.Combine(candidate, NativeFormatLibrary)))
                    {
                        return candidate;
                    }
                }

                directory = directory.Parent;
            }
        }

        return null;
    }

    private static unsafe string ErrorString(int error)
    {
        var buffer = new byte[1024];
        fixed (byte* pointer = buffer)
        {
            if (ffmpeg.av_strerror(error, pointer, (ulong)buffer.Length) < 0)
            {
                return error.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            return Marshal.PtrToStringAnsi((IntPtr)pointer) ?? string.Empty;
        }
    }
}
