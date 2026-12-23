using System.Numerics;
using System.Runtime.InteropServices;
using FFmpeg.AutoGen;
using FftSharp;
using RipVerify.Core.Abstractions;
using RipVerify.Core.Models;
using Serilog;

namespace RipVerify.Infrastructure.Audio;

public sealed class SpectrumAnalysisService : ISpectrumAnalysisService, IDisposable
{
    private const string NativeFormatLibrary = "avformat-63.dll";
    private const int ErrorEagain = -11;
    private const int PaletteLutSize = 4096;
    private static readonly object InitializationLock = new();
    private static bool _initialized;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private CachedAudio? _cache;
    private CachedSpectrogram? _spectrogramCache;

    public Task<SpectrumAnalysisResult> AnalyzeAsync(
        string filePath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
        => AnalyzeAsync(filePath, new SpectrumAnalysisOptions(), progress, cancellationToken);

    public async Task<SpectrumAnalysisResult> AnalyzeAsync(
        string filePath,
        SpectrumAnalysisOptions options,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return new SpectrumAnalysisResult { ErrorKey = "Spectrum_ErrorFileNotFound", AppliedOptions = options };
        }

        try
        {
            return await Task.Run(() => AnalyzeCore(filePath, options ?? new SpectrumAnalysisOptions(), progress, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new SpectrumAnalysisResult { IsCancelled = true, AppliedOptions = options };
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Spectrum analysis failed for {FilePath}", filePath);
            return new SpectrumAnalysisResult
            {
                ErrorKey = "Spectrum_ErrorAnalysisFailed",
                ErrorDetail = ex.Message,
                AppliedOptions = options
            };
        }
    }

    private SpectrumAnalysisResult AnalyzeCore(
        string filePath,
        SpectrumAnalysisOptions options,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _gate.Wait(cancellationToken);
        try
        {
            EnsureCache(filePath, progress, cancellationToken);
            if (_cache is null || _cache.SampleCount == 0)
            {
                return new SpectrumAnalysisResult
                {
                    FileInfo = _cache?.Info,
                    ErrorKey = _cache?.DecodeErrorKey ?? "Spectrum_ErrorDecodeFailed",
                    ErrorDetail = _cache?.DecodeErrorDetail,
                    AppliedOptions = options.Normalize(_cache?.Info.Channels ?? 1)
                };
            }

            var effectiveChannels = Math.Max(_cache.Info.Channels, _cache.SourceChannels);
            var normalized = options.Normalize(effectiveChannels);
            cancellationToken.ThrowIfCancellationRequested();

            SpectrogramData spectrogram;
            if (CanReuseSpectrogram(filePath, normalized))
            {
                progress?.Report(0.58);
                spectrogram = ColorizeSpectrogram(_spectrogramCache!, normalized, cancellationToken);
            }
            else
            {
                var mono = SelectChannelSamples(_cache, normalized.Channel);
                progress?.Report(0.58);
                spectrogram = ComputeSpectrogram(filePath, mono, _cache.Info.SampleRate, normalized, progress, cancellationToken);
            }

            progress?.Report(1.0);

            return new SpectrumAnalysisResult
            {
                FileInfo = _cache.Info,
                Spectrogram = spectrogram,
                AppliedOptions = normalized
            };
        }
        finally
        {
            _gate.Release();
        }
    }

    private void EnsureCache(string filePath, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (_cache is not null &&
            string.Equals(_cache.FilePath, filePath, StringComparison.OrdinalIgnoreCase) &&
            _cache.DecodeErrorKey is null)
        {
            progress?.Report(0.55);
            return;
        }

        _cache = null;
        _spectrogramCache = null;
        cancellationToken.ThrowIfCancellationRequested();

        var probe = Probe(filePath);
        if (probe is null)
        {
            _cache = new CachedAudio
            {
                FilePath = filePath,
                Info = new AudioFileInfo { FilePath = filePath, FileName = Path.GetFileName(filePath) },
                DecodeErrorKey = "Spectrum_ErrorUnsupportedOrUnreadable"
            };
            return;
        }

        var info = probe;
        if (info.SampleRate <= 0 || info.Channels <= 0)
        {
            info = info with
            {
                SampleRate = info.SampleRate > 0 ? info.SampleRate : 44100,
                Channels = info.Channels > 0 ? info.Channels : 2
            };
        }

        progress?.Report(0.05);
        cancellationToken.ThrowIfCancellationRequested();

        var decoded = DecodeInterleaved(filePath, info.SampleRate, progress, cancellationToken, out var decodeError);
        if (decoded.Samples is null || decoded.SampleCount == 0)
        {
            _cache = new CachedAudio
            {
                FilePath = filePath,
                Info = info,
                DecodeErrorKey = "Spectrum_ErrorDecodeFailed",
                DecodeErrorDetail = decodeError
            };
            return;
        }

        var sampleRate = info.SampleRate > 0 ? info.SampleRate : 44100;
        var effectiveChannels = Math.Max(info.Channels, decoded.Channels);
        if (effectiveChannels > 0)
        {
            info = info with { Channels = effectiveChannels };
        }
        if (info.Duration <= TimeSpan.Zero)
        {
            info = info with { Duration = TimeSpan.FromSeconds(decoded.SampleCount / (double)sampleRate) };
        }

        _cache = new CachedAudio
        {
            FilePath = filePath,
            Info = info,
            SamplesInterleaved = decoded.Samples,
            SampleCount = decoded.SampleCount,
            SourceChannels = decoded.Channels
        };

        progress?.Report(0.55);
    }

    private static float[] SelectChannelSamples(CachedAudio cache, SpectrumChannelMode mode)
    {
        var count = cache.SampleCount;
        var src = cache.SamplesInterleaved;
        var channels = cache.SourceChannels <= 0 ? 1 : cache.SourceChannels;
        if (count <= 0 || src.Length == 0)
        {
            return Array.Empty<float>();
        }

        if (channels <= 1)
        {
            if (src.Length == count)
            {
                return src;
            }

            var monoOnly = new float[count];
            Array.Copy(src, monoOnly, count);
            return monoOnly;
        }

        if (mode == SpectrumChannelMode.Mix)
        {
            var mix = new float[count];
            for (var i = 0; i < count; i++)
            {
                var baseIdx = i * channels;
                var l = src[baseIdx];
                var r = channels > 1 ? src[baseIdx + 1] : l;
                mix[i] = (l + r) * 0.5f;
            }
            return mix;
        }

        var chIndex = mode == SpectrumChannelMode.Left ? 0 : Math.Min(1, channels - 1);
        var channel = new float[count];
        for (var i = 0; i < count; i++)
        {
            channel[i] = src[i * channels + chIndex];
        }
        return channel;
    }

    private static AudioFileInfo? Probe(string filePath)
    {
        AudioFileInfo? tagInfo = null;
        try
        {
            using var tagFile = TagLib.File.Create(filePath);
            tagInfo = new AudioFileInfo
            {
                FilePath = filePath,
                FileName = Path.GetFileName(filePath),
                CodecName = tagFile.Properties.Description ?? string.Empty,
                FormatName = Path.GetExtension(filePath).TrimStart('.').ToUpperInvariant(),
                SampleRate = tagFile.Properties.AudioSampleRate,
                Channels = tagFile.Properties.AudioChannels,
                BitsPerSample = tagFile.Properties.BitsPerSample,
                BitrateKbps = tagFile.Properties.AudioBitrate,
                Duration = tagFile.Properties.Duration
            };
        }
        catch
        {
        }

        var ffProbe = ProbeFfmpeg(filePath) ?? ProbeFfmpegExtracted(filePath);
        if (ffProbe is null && tagInfo is null)
        {
            return null;
        }

        if (ffProbe is null)
        {
            return tagInfo;
        }

        if (tagInfo is null)
        {
            return ffProbe;
        }

        return tagInfo with
        {
            CodecName = !string.IsNullOrWhiteSpace(ffProbe.CodecName) ? ffProbe.CodecName : tagInfo.CodecName,
            FormatName = !string.IsNullOrWhiteSpace(ffProbe.FormatName) ? ffProbe.FormatName : tagInfo.FormatName,
            SampleRate = tagInfo.SampleRate > 0 ? tagInfo.SampleRate : ffProbe.SampleRate,
            Channels = tagInfo.Channels > 0 ? tagInfo.Channels : ffProbe.Channels,
            BitsPerSample = tagInfo.BitsPerSample > 0 ? tagInfo.BitsPerSample : ffProbe.BitsPerSample,
            BitrateKbps = tagInfo.BitrateKbps > 0 ? tagInfo.BitrateKbps : ffProbe.BitrateKbps,
            Duration = tagInfo.Duration > TimeSpan.Zero ? tagInfo.Duration : ffProbe.Duration
        };
    }

    private static AudioFileInfo? ProbeFfmpegExtracted(string filePath)
    {
        if (!TryExtractFlacStream(filePath, out var tempPath))
        {
            return null;
        }

        try
        {
            return ProbeFfmpegCore(tempPath);
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
        }
    }

    private static unsafe AudioFileInfo? ProbeFfmpeg(string filePath) => ProbeFfmpegCore(filePath);

    private static unsafe AudioFileInfo? ProbeFfmpegCore(string filePath)
    {
        if (!EnsureInitialized())
        {
            return null;
        }

        AVFormatContext* formatContext = null;
        try
        {
            var openResult = ffmpeg.avformat_open_input(&formatContext, filePath, null, null);
            if (openResult < 0)
            {
                Log.Warning("FFmpeg probe could not open {FilePath}: {Error}", filePath, ErrorString(openResult));
                return null;
            }

            if (ffmpeg.avformat_find_stream_info(formatContext, null) < 0)
            {
                ffmpeg.avformat_close_input(&formatContext);
                return null;
            }

            var audioStreamIndex = ffmpeg.av_find_best_stream(
                formatContext,
                AVMediaType.AVMEDIA_TYPE_AUDIO,
                -1, -1, null, 0);
            if (audioStreamIndex < 0)
            {
                ffmpeg.avformat_close_input(&formatContext);
                return null;
            }

            var stream = formatContext->streams[audioStreamIndex];
            var codecPar = stream->codecpar;

            var sampleRate = codecPar->sample_rate;
            var channels = codecPar->ch_layout.nb_channels;
            var bits = codecPar->bits_per_raw_sample;
            if (bits <= 0) bits = codecPar->bits_per_coded_sample;
            if (bits <= 0)
            {
                bits = ffmpeg.av_get_bytes_per_sample((AVSampleFormat)codecPar->format) * 8;
                if (bits < 0) bits = 0;
            }

            var bitRate = codecPar->bit_rate;
            if (bitRate <= 0) bitRate = formatContext->bit_rate;
            var bitrateKbps = bitRate > 0 ? (int)Math.Round(bitRate / 1000.0) : 0;

            var codecName = ffmpeg.avcodec_get_name(codecPar->codec_id);
            codecName = string.IsNullOrWhiteSpace(codecName) ? string.Empty : codecName.ToUpperInvariant();

            string formatName = string.Empty;
            if (formatContext->iformat != null)
            {
                var longName = Marshal.PtrToStringAnsi((IntPtr)formatContext->iformat->long_name);
                var shortName = Marshal.PtrToStringAnsi((IntPtr)formatContext->iformat->name);
                formatName = !string.IsNullOrWhiteSpace(longName) ? longName : (shortName ?? string.Empty);
            }

            double durationSeconds = 0;
            if (formatContext->duration > 0)
            {
                durationSeconds = formatContext->duration / (double)ffmpeg.AV_TIME_BASE;
            }
            else if (stream->duration > 0 && stream->time_base.den > 0)
            {
                durationSeconds = stream->duration * stream->time_base.num / (double)stream->time_base.den;
            }

            ffmpeg.avformat_close_input(&formatContext);

            return new AudioFileInfo
            {
                FilePath = filePath,
                FileName = Path.GetFileName(filePath),
                CodecName = codecName,
                FormatName = formatName,
                SampleRate = sampleRate,
                Channels = channels,
                BitsPerSample = bits,
                BitrateKbps = bitrateKbps,
                Duration = durationSeconds > 0 ? TimeSpan.FromSeconds(durationSeconds) : TimeSpan.Zero
            };
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "FFmpeg probe failed for {FilePath}", filePath);
            if (formatContext != null)
            {
                ffmpeg.avformat_close_input(&formatContext);
            }
            return null;
        }
    }

    private static DecodedAudio DecodeInterleaved(
        string filePath,
        int sampleRate,
        IProgress<double>? progress,
        CancellationToken cancellationToken,
        out string? errorDetail)
    {
        var decoded = DecodeInterleavedCore(filePath, sampleRate, progress, cancellationToken, out errorDetail);
        if (decoded.Samples != null && decoded.SampleCount > 0)
        {
            return decoded;
        }

        if (TryExtractFlacStream(filePath, out var tempPath))
        {
            try
            {
                var retry = DecodeInterleavedCore(tempPath, sampleRate, progress, cancellationToken, out var retryError);
                if (retry.Samples != null && retry.SampleCount > 0)
                {
                    errorDetail = null;
                    return retry;
                }

                errorDetail = retryError ?? errorDetail;
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            }
        }

        return decoded;
    }

    private static unsafe DecodedAudio DecodeInterleavedCore(
        string filePath,
        int sampleRate,
        IProgress<double>? progress,
        CancellationToken cancellationToken,
        out string? errorDetail)
    {
        errorDetail = null;
        if (!EnsureInitialized())
        {
            return default;
        }

        if (sampleRate <= 0)
        {
            sampleRate = 44100;
        }

        AVFormatContext* formatContext = null;
        AVCodecContext* codecContext = null;
        AVPacket* packet = null;
        AVFrame* frame = null;
        SwrContext* swrContext = null;
        AVChannelLayout outputLayout = default;

        try
        {
            var openResult = ffmpeg.avformat_open_input(&formatContext, filePath, null, null);
            if (openResult < 0)
            {
                errorDetail = ErrorString(openResult);
                Log.Warning("FFmpeg could not open {FilePath}: {Error}", filePath, errorDetail);
                return default;
            }

            var streamInfoResult = ffmpeg.avformat_find_stream_info(formatContext, null);
            if (streamInfoResult < 0)
            {
                errorDetail = ErrorString(streamInfoResult);
                Log.Warning("FFmpeg could not read stream info for {FilePath}: {Error}", filePath, errorDetail);
                return default;
            }

            var audioStreamIndex = ffmpeg.av_find_best_stream(formatContext, AVMediaType.AVMEDIA_TYPE_AUDIO, -1, -1, null, 0);
            if (audioStreamIndex < 0)
            {
                errorDetail = ErrorString(audioStreamIndex);
                Log.Warning("FFmpeg found no audio stream in {FilePath}: {Error}", filePath, errorDetail);
                return default;
            }

            var stream = formatContext->streams[audioStreamIndex];
            var codecParameters = stream->codecpar;
            var codec = ffmpeg.avcodec_find_decoder(codecParameters->codec_id);
            if (codec == null)
            {
                errorDetail = "No decoder available for audio stream.";
                Log.Warning("FFmpeg has no decoder for {FilePath}", filePath);
                return default;
            }

            codecContext = ffmpeg.avcodec_alloc_context3(codec);
            if (codecContext == null)
            {
                errorDetail = "Failed to allocate codec context.";
                return default;
            }

            var paramsResult = ffmpeg.avcodec_parameters_to_context(codecContext, codecParameters);
            if (paramsResult < 0)
            {
                errorDetail = ErrorString(paramsResult);
                return default;
            }

            var openCodecResult = ffmpeg.avcodec_open2(codecContext, codec, null);
            if (openCodecResult < 0)
            {
                errorDetail = ErrorString(openCodecResult);
                return default;
            }

            if (codecContext->ch_layout.nb_channels == 0)
            {
                var inputChannels = codecParameters->ch_layout.nb_channels > 0 ? codecParameters->ch_layout.nb_channels : 2;
                ffmpeg.av_channel_layout_default(&codecContext->ch_layout, inputChannels);
            }

            var inputSampleRate = codecContext->sample_rate > 0 ? codecContext->sample_rate : codecParameters->sample_rate;
            if (inputSampleRate <= 0) inputSampleRate = sampleRate;

            var outputChannels = Math.Max(1, codecContext->ch_layout.nb_channels);
            if (outputChannels > 2) outputChannels = 2;
            ffmpeg.av_channel_layout_default(&outputLayout, outputChannels);

            var swrAllocResult = ffmpeg.swr_alloc_set_opts2(
                &swrContext,
                &outputLayout,
                AVSampleFormat.AV_SAMPLE_FMT_FLT,
                sampleRate,
                &codecContext->ch_layout,
                codecContext->sample_fmt,
                inputSampleRate,
                0,
                null);
            if (swrAllocResult < 0 || swrContext == null)
            {
                errorDetail = swrAllocResult < 0 ? ErrorString(swrAllocResult) : "Failed to allocate resampler context.";
                return default;
            }

            var swrInitResult = ffmpeg.swr_init(swrContext);
            if (swrInitResult < 0)
            {
                errorDetail = ErrorString(swrInitResult);
                return default;
            }

            packet = ffmpeg.av_packet_alloc();
            frame = ffmpeg.av_frame_alloc();
            if (packet == null || frame == null)
            {
                errorDetail = "Failed to allocate decode buffers.";
                return default;
            }

            double durationSeconds = 0;
            if (formatContext->duration > 0)
            {
                durationSeconds = formatContext->duration / (double)ffmpeg.AV_TIME_BASE;
            }
            else if (stream->duration > 0 && stream->time_base.den > 0)
            {
                durationSeconds = stream->duration * stream->time_base.num / (double)stream->time_base.den;
            }

            var estimatedFrames = durationSeconds > 0
                ? (int)Math.Min((long)int.MaxValue / Math.Max(1, outputChannels) - 4096L, (long)Math.Ceiling(durationSeconds * sampleRate) + sampleRate)
                : sampleRate * 30;
            if (estimatedFrames < 4096) estimatedFrames = 4096;

            var buffer = new float[estimatedFrames * outputChannels];
            var sampleCount = 0;

            void ReportDecodeProgress()
            {
                var fraction = Math.Min(1.0, sampleCount / (double)estimatedFrames);
                progress?.Report(0.05 + 0.45 * fraction);
            }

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
                    if (sendResult < 0 && sendResult != ErrorEagain)
                    {
                        errorDetail = ErrorString(sendResult);
                        ffmpeg.av_packet_unref(packet);
                        return default;
                    }

                    if (!DrainFloatFrames(codecContext, frame, swrContext, outputChannels, ref buffer, ref sampleCount, cancellationToken))
                    {
                        errorDetail ??= "Failed to decode audio frames.";
                        ffmpeg.av_packet_unref(packet);
                        return default;
                    }
                    ReportDecodeProgress();
                }

                ffmpeg.av_packet_unref(packet);
            }

            ffmpeg.avcodec_send_packet(codecContext, null);
            if (!DrainFloatFrames(codecContext, frame, swrContext, outputChannels, ref buffer, ref sampleCount, cancellationToken))
            {
                errorDetail ??= "Failed to decode audio frames.";
                return default;
            }
            ReportDecodeProgress();

            FlushFloatResampler(swrContext, outputChannels, ref buffer, ref sampleCount, cancellationToken);
            ReportDecodeProgress();

            if (sampleCount == 0)
            {
                errorDetail = "No audio samples decoded.";
                return new DecodedAudio(Array.Empty<float>(), 0, outputChannels);
            }

            var totalFloats = sampleCount * outputChannels;
            if (totalFloats != buffer.Length) Array.Resize(ref buffer, totalFloats);
            return new DecodedAudio(buffer, sampleCount, outputChannels);
        }
        finally
        {
            if (swrContext != null) ffmpeg.swr_free(&swrContext);
            if (frame != null) ffmpeg.av_frame_free(&frame);
            if (packet != null) ffmpeg.av_packet_free(&packet);
            if (codecContext != null) ffmpeg.avcodec_free_context(&codecContext);
            if (formatContext != null) ffmpeg.avformat_close_input(&formatContext);
            if (outputLayout.nb_channels != 0) ffmpeg.av_channel_layout_uninit(&outputLayout);
        }
    }

    private static unsafe bool DrainFloatFrames(
        AVCodecContext* codecContext,
        AVFrame* frame,
        SwrContext* swrContext,
        int outputChannels,
        ref float[] buffer,
        ref int sampleCount,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var receiveResult = ffmpeg.avcodec_receive_frame(codecContext, frame);
            if (receiveResult == ffmpeg.AVERROR_EOF || receiveResult == ErrorEagain)
            {
                return true;
            }
            if (receiveResult < 0)
            {
                return false;
            }

            var capacity = Math.Max(frame->nb_samples, ffmpeg.swr_get_out_samples(swrContext, frame->nb_samples));
            if (capacity <= 0) capacity = frame->nb_samples;

            byte* outBuffer = null;
            var outData = &outBuffer;
            var allocResult = ffmpeg.av_samples_alloc(outData, null, outputChannels, capacity, AVSampleFormat.AV_SAMPLE_FMT_FLT, 0);
            if (allocResult < 0) return false;

            try
            {
                var converted = ffmpeg.swr_convert(swrContext, outData, capacity, frame->extended_data, frame->nb_samples);
                if (converted < 0) return false;
                if (converted > 0)
                {
                    AppendSamples((IntPtr)outBuffer, converted * outputChannels, outputChannels, ref buffer, ref sampleCount);
                }
            }
            finally
            {
                ffmpeg.av_freep((void**)&outBuffer);
                ffmpeg.av_frame_unref(frame);
            }
        }
    }

    private static unsafe void FlushFloatResampler(
        SwrContext* swrContext,
        int outputChannels,
        ref float[] buffer,
        ref int sampleCount,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            const int capacity = 4096;
            byte* outBuffer = null;
            var outData = &outBuffer;
            if (ffmpeg.av_samples_alloc(outData, null, outputChannels, capacity, AVSampleFormat.AV_SAMPLE_FMT_FLT, 0) < 0)
            {
                return;
            }

            try
            {
                var converted = ffmpeg.swr_convert(swrContext, outData, capacity, null, 0);
                if (converted <= 0) return;
                AppendSamples((IntPtr)outBuffer, converted * outputChannels, outputChannels, ref buffer, ref sampleCount);
            }
            finally
            {
                ffmpeg.av_freep((void**)&outBuffer);
            }
        }
    }

    private static void AppendSamples(IntPtr source, int floatsToCopy, int outputChannels, ref float[] buffer, ref int sampleCount)
    {
        if (floatsToCopy <= 0) return;
        var needed = (long)(sampleCount * outputChannels) + floatsToCopy;
        if (needed > buffer.Length)
        {
            var newSize = Math.Max((long)buffer.Length * 2, needed);
            var capped = (int)Math.Min(newSize, (long)int.MaxValue - 8);
            if (capped < needed) throw new InvalidOperationException("Decoded audio exceeds maximum supported buffer size.");
            Array.Resize(ref buffer, capped);
        }

        Marshal.Copy(source, buffer, sampleCount * outputChannels, floatsToCopy);
        sampleCount += floatsToCopy / outputChannels;
    }

    private static bool TryExtractFlacStream(string filePath, out string extractedPath)
    {
        extractedPath = string.Empty;
        try
        {
            using var fs = File.OpenRead(filePath);
            if (fs.Length < 16) return false;

            var header = new byte[16];
            var headerRead = fs.Read(header, 0, header.Length);
            if (headerRead < 4) return false;

            long startOffset = 0;
            if (headerRead >= 10 && header[0] == (byte)'I' && header[1] == (byte)'D' && header[2] == (byte)'3')
            {
                var size = ((header[6] & 0x7F) << 21)
                         | ((header[7] & 0x7F) << 14)
                         | ((header[8] & 0x7F) << 7)
                         | (header[9] & 0x7F);
                startOffset = 10L + size;
                if ((header[5] & 0x10) != 0) startOffset += 10;
                if (startOffset < 0 || startOffset >= fs.Length) return false;
            }

            long endOffset = fs.Length;
            if (fs.Length >= 128)
            {
                fs.Seek(-128, SeekOrigin.End);
                var tag = new byte[3];
                if (fs.Read(tag, 0, 3) == 3 && tag[0] == (byte)'T' && tag[1] == (byte)'A' && tag[2] == (byte)'G')
                {
                    endOffset = fs.Length - 128;
                }
            }

            if (endOffset <= startOffset) return false;

            fs.Seek(startOffset, SeekOrigin.Begin);
            var scan = new byte[4096];
            var scanRead = fs.Read(scan, 0, scan.Length);
            var markerOffset = -1;
            for (var i = 0; i <= scanRead - 4; i++)
            {
                if (scan[i] == (byte)'f' && scan[i + 1] == (byte)'L' && scan[i + 2] == (byte)'a' && scan[i + 3] == (byte)'C')
                {
                    markerOffset = i;
                    break;
                }
            }

            if (markerOffset < 0)
            {
                return false;
            }

            var flacOffset = startOffset + markerOffset;
            if (flacOffset <= 0 || flacOffset >= endOffset) return false;

            var tempPath = Path.Combine(Path.GetTempPath(), $"ripverify-spectrum-{Guid.NewGuid():N}.flac");
            fs.Seek(flacOffset, SeekOrigin.Begin);
            using (var outStream = File.Create(tempPath))
            {
                var remaining = endOffset - flacOffset;
                var buffer = new byte[81920];
                while (remaining > 0)
                {
                    var toRead = (int)Math.Min(buffer.Length, remaining);
                    var read = fs.Read(buffer, 0, toRead);
                    if (read <= 0) break;
                    outStream.Write(buffer, 0, read);
                    remaining -= read;
                }
            }

            var info = new FileInfo(tempPath);
            if (!info.Exists || info.Length < 8)
            {
                try { File.Delete(tempPath); } catch { }
                return false;
            }

            extractedPath = tempPath;
            return true;
        }
        catch
        {
            if (!string.IsNullOrEmpty(extractedPath))
            {
                try { if (File.Exists(extractedPath)) File.Delete(extractedPath); } catch { }
                extractedPath = string.Empty;
            }
            return false;
        }
    }

    private bool CanReuseSpectrogram(string filePath, SpectrumAnalysisOptions options)
        => _spectrogramCache is not null
           && string.Equals(_spectrogramCache.FilePath, filePath, StringComparison.OrdinalIgnoreCase)
           && _spectrogramCache.FftSize == options.FftSize
           && _spectrogramCache.Channel == options.Channel
           && string.Equals(_spectrogramCache.WindowFunction, options.WindowFunction, StringComparison.OrdinalIgnoreCase);

    private SpectrogramData ComputeSpectrogram(
        string filePath,
        float[] samples,
        int sampleRate,
        SpectrumAnalysisOptions options,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        var fftSize = Array.IndexOf(SpectrumAnalysisOptions.SupportedFftSizes, options.FftSize) >= 0 ? options.FftSize : 4096;
        const int height = 512;
        const int maxWidth = 4096;

        if (sampleRate <= 0) sampleRate = 44100;
        var nyquist = sampleRate / 2.0;
        var durationSeconds = samples.Length / (double)sampleRate;

        if (samples.Length < fftSize)
        {
            Array.Resize(ref samples, fftSize);
        }

        var hop = Math.Max(1, fftSize - fftSize / 4);
        var frameCount = Math.Max(1, (samples.Length - fftSize) / hop + 1);
        var width = Math.Max(1, Math.Min(maxWidth, frameCount));
        var framesPerColumn = Math.Max(1, (int)Math.Ceiling(frameCount / (double)width));
        width = Math.Max(1, (int)Math.Ceiling(frameCount / (double)framesPerColumn));

        var binCount = fftSize / 2 + 1;
        var dbValues = new float[width * height];

        var rowBin = new int[height];
        for (var y = 0; y < height; y++)
        {
            var t = height <= 1 ? 0.0 : y / (double)(height - 1);
            var freq = t * nyquist;
            var bin = (int)Math.Round(freq * fftSize / sampleRate);
            rowBin[y] = Math.Clamp(bin, 0, binCount - 1);
        }

        var window = CreateHannWindow(fftSize);
        double wsum = 0;
        for (var i = 0; i < fftSize; i++) wsum += window[i];
        var invWsum2 = 1.0 / (wsum * wsum);
        var nyquistBin = binCount - 1;

        var workerCount = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        var completedColumns = 0;
        Parallel.For(
            0,
            width,
            new ParallelOptions
            {
                MaxDegreeOfParallelism = workerCount,
                CancellationToken = cancellationToken
            },
            () => new ColumnBuffers(fftSize, binCount),
            (col, _, buffers) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                ComputeColumn(
                    col, samples, width, height, frameCount, framesPerColumn, hop,
                    fftSize, binCount, nyquistBin, window, invWsum2, rowBin, dbValues, buffers);

                var completed = Interlocked.Increment(ref completedColumns);
                if ((completed & 31) == 0)
                {
                    progress?.Report(0.58 + 0.42 * completed / (double)width);
                }

                return buffers;
            },
            _ => { });

        _spectrogramCache = new CachedSpectrogram
        {
            FilePath = filePath,
            FftSize = fftSize,
            WindowFunction = options.WindowFunction ?? "Hann",
            Channel = options.Channel,
            Width = width,
            Height = height,
            DbValues = dbValues,
            MaxFrequency = nyquist,
            DurationSeconds = durationSeconds
        };

        return ColorizeSpectrogram(_spectrogramCache, options, cancellationToken);
    }

    private static void ComputeColumn(
        int col,
        float[] samples,
        int width,
        int height,
        int frameCount,
        int framesPerColumn,
        int hop,
        int fftSize,
        int binCount,
        int nyquistBin,
        double[] window,
        double invWsum2,
        int[] rowBin,
        float[] dbValues,
        ColumnBuffers buffers)
    {
        var complex = buffers.ComplexValues;
        var columnPower = buffers.Power;
        Array.Clear(columnPower, 0, columnPower.Length);
        var startFrame = col * framesPerColumn;
        var endFrame = Math.Min(frameCount, startFrame + framesPerColumn);
        var framesInCol = Math.Max(1, endFrame - startFrame);

        for (var f = startFrame; f < endFrame; f++)
        {
            var start = f * hop;
            for (var i = 0; i < fftSize; i++)
            {
                var idx = start + i;
                var sample = idx < samples.Length ? samples[idx] : 0f;
                complex[i] = new Complex(sample * window[i], 0);
            }

            FFT.Forward(complex);
            for (var b = 1; b < binCount; b++)
            {
                var re = complex[b].Real;
                var im = complex[b].Imaginary;
                var m2 = (re * re + im * im) * invWsum2;
                var pw = b == nyquistBin ? m2 : 2.0 * m2;
                columnPower[b] += pw;
            }
        }

        for (var y = 0; y < height; y++)
        {
            var srcBin = rowBin[y];
            var p = columnPower[srcBin] / framesInCol;
            var db = 10.0 * Math.Log10(p + 1e-12);
            var imgY = height - 1 - y;
            dbValues[imgY * width + col] = (float)db;
        }
    }

    private static SpectrogramData ColorizeSpectrogram(
        CachedSpectrogram cache,
        SpectrumAnalysisOptions options,
        CancellationToken cancellationToken)
    {
        var maxDbVis = options.MaxDb;
        var minDbVis = options.MinDb;
        var gamma = options.Gamma;
        if (!(maxDbVis > minDbVis)) maxDbVis = minDbVis + 1.0;
        if (!(gamma > 0)) gamma = 1.0;
        var invRange = 1.0 / (maxDbVis - minDbVis);
        var palette = Array.IndexOf(SpectrumPalettes.Supported, options.Palette) >= 0 ? options.Palette : SpectrumPalette.Mako;
        var lut = BuildPaletteLut(gamma, palette);
        var pixels = new byte[cache.Width * cache.Height * 4];

        for (var i = 0; i < cache.DbValues.Length; i++)
        {
            if ((i & 16383) == 0) cancellationToken.ThrowIfCancellationRequested();
            var norm = (cache.DbValues[i] - minDbVis) * invRange;
            var idx = norm <= 0 ? 0 : norm >= 1 ? PaletteLutSize - 1 : (int)(norm * (PaletteLutSize - 1) + 0.5);
            var pixel = i * 4;
            var color = idx * 3;
            pixels[pixel + 0] = lut[color + 2];
            pixels[pixel + 1] = lut[color + 1];
            pixels[pixel + 2] = lut[color];
            pixels[pixel + 3] = 255;
        }

        return new SpectrogramData
        {
            Width = cache.Width,
            Height = cache.Height,
            PixelsBgra = pixels,
            MinDb = minDbVis,
            MaxDb = maxDbVis,
            Gamma = gamma,
            MaxFrequency = cache.MaxFrequency,
            DurationSeconds = cache.DurationSeconds,
            FftSize = cache.FftSize,
            WindowFunction = cache.WindowFunction,
            ChannelMode = cache.Channel,
            Palette = palette
        };
    }

    private static byte[] BuildPaletteLut(double gamma, SpectrumPalette palette)
    {
        var stops = SpectrumPalettes.GetStops(palette);
        var lut = new byte[PaletteLutSize * 3];
        for (var i = 0; i < PaletteLutSize; i++)
        {
            var t = Math.Pow(i / (double)(PaletteLutSize - 1), gamma);
            var from = stops[0];
            var to = stops[^1];
            for (var s = 1; s < stops.Count; s++)
            {
                if (t <= stops[s].Offset)
                {
                    from = stops[s - 1];
                    to = stops[s];
                    break;
                }
            }

            var k = to.Offset > from.Offset ? (t - from.Offset) / (to.Offset - from.Offset) : 0.0;
            k = k <= 0 ? 0 : k >= 1 ? 1 : k;
            lut[i * 3 + 0] = (byte)Math.Clamp((int)Math.Round(Lerp(from.R, to.R, k)), 0, 255);
            lut[i * 3 + 1] = (byte)Math.Clamp((int)Math.Round(Lerp(from.G, to.G, k)), 0, 255);
            lut[i * 3 + 2] = (byte)Math.Clamp((int)Math.Round(Lerp(from.B, to.B, k)), 0, 255);
        }

        return lut;
    }

    private static double[] CreateHannWindow(int length)
    {
        var window = new double[length];
        if (length <= 1)
        {
            if (length == 1) window[0] = 1.0;
            return window;
        }

        for (var i = 0; i < length; i++)
        {
            window[i] = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (length - 1)));
        }

        return window;
    }

    private static double Lerp(double a, double b, double k) => a + (b - a) * k;

    private static double Lerp(byte a, byte b, double k) => a + (b - a) * k;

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
                    "Native FFmpeg libraries were not found. Expected {Library} under ffmpeg.",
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

    public void Dispose()
    {
        _cache = null;
        _spectrogramCache = null;
        _gate.Dispose();
    }

    private sealed class CachedAudio
    {
        public string FilePath { get; init; } = string.Empty;
        public AudioFileInfo Info { get; init; } = new();
        public float[] SamplesInterleaved { get; init; } = Array.Empty<float>();
        public int SampleCount { get; init; }
        public int SourceChannels { get; init; }
        public string? DecodeErrorKey { get; init; }
        public string? DecodeErrorDetail { get; init; }
    }

    private sealed class CachedSpectrogram
    {
        public string FilePath { get; init; } = string.Empty;
        public int FftSize { get; init; }
        public string WindowFunction { get; init; } = "Hann";
        public SpectrumChannelMode Channel { get; init; }
        public int Width { get; init; }
        public int Height { get; init; }
        public float[] DbValues { get; init; } = Array.Empty<float>();
        public double MaxFrequency { get; init; }
        public double DurationSeconds { get; init; }
    }

    private readonly record struct DecodedAudio(float[]? Samples, int SampleCount, int Channels);

    private sealed class ColumnBuffers(int fftSize, int binCount)
    {
        public Complex[] ComplexValues { get; } = new Complex[fftSize];
        public double[] Power { get; } = new double[binCount];
    }
}
