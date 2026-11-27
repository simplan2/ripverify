RipVerify minimal FFmpeg runtime (LGPL v2.1+)
============================================

Provenance
----------
- Source: FFmpeg 9.0.2 official release (https://ffmpeg.org/releases/ffmpeg-9.0.2.tar.xz)
- Source archive SHA256: 8C3850283EB25FA026482078A04051E0BE17347B09EF81A0849BEC15A96E002E
- Source archive size: 12040788 bytes
- Build date: 2026-11-20
- Build host/toolchain: Windows (win32), MSYS2 UCRT64 (x86_64-w64-mingw32 gcc), nasm
- Target: mingw32 x86_64 shared libraries (ABI: avcodec-63, avformat-63, avutil-61, swresample-7)
- License: LGPL version 2.1 or later (see LICENSE.txt). This is a minimal rebuild with --disable-everything and only selected components enabled.

Configure options
-----------------
--target-os=mingw32 --arch=x86_64 --cc=gcc
--enable-shared --disable-static
--disable-everything --disable-autodetect
--disable-programs --disable-doc --disable-debug --disable-network
--disable-avdevice --disable-avfilter --disable-swscale
--disable-encoders --disable-muxers --disable-filters --disable-hwaccels --disable-devices
--disable-pthreads
--enable-protocol=file
--enable-demuxer=flac,wav,ape,wv,mp3,mov,aac,ogg,matroska
--enable-decoder=flac,ape,wavpack,mp3,mp3float,pcm_u8,pcm_s8,pcm_s16le,pcm_s16be,pcm_s24le,pcm_s24be,pcm_s32le,pcm_s32be,pcm_f32le,pcm_f32be,pcm_f64le,pcm_f64be,pcm_alaw,pcm_mulaw,aac,alac,vorbis,opus
--enable-parser=mpegaudio,aac,vorbis,opus

Post-configure tweaks (config.h)
--------------------------------
- #define HAVE_CLOCK_GETTIME 0
- #define HAVE_NANOSLEEP 0
- Threading as configured by FFmpeg: HAVE_PTHREADS 0, HAVE_W32THREADS 1

Enabled component coverage (spectrum analysis decode/probe)
-----------------------------------------------------------
- Original/lossless: flac, wav (pcm*), ape, wv/wavpack, mp3
- Added containers/formats: m4a/mp4/mov (AAC/ALAC), aac (ADTS), ogg (Vorbis/Opus), opus, webm/matroska (Vorbis/Opus), weba
- Demuxers: flac, wav, ape, wv, mp3, mov, aac, ogg, matroska
- Decoders: flac, ape, wavpack, mp3/mp3float, pcm_u8/s8/s16le/be/s24le/be/s32le/be/f32le/be/f64le/be/alaw/mulaw, aac, alac, vorbis, opus
- Parsers: mpegaudio, aac, vorbis, opus
- Protocol: file

Binaries
--------
- avcodec-63.dll     1471003 bytes  SHA256 F4895AF1310AE376F1A3C51D1944CB5E3C133C7ABE27157646FFDC5FBC1C631C
- avformat-63.dll     821650 bytes  SHA256 31922057D7E51D5F9C2010D097B1E8E92AFD3A6394A459D12E3ED69E6DFE8264
- avutil-61.dll      1226854 bytes  SHA256 BDF772866F2AEA2FECDF23E4516487E46924E464044540F163A4390CD318D401
- swresample-7.dll    226375 bytes  SHA256 27BE9665E323BF7C6BD5343B24216C6B111B60584F97C9391FA6A2B0686D6958

Notes
-----
- Built for RipVerify spectrum decode/probe use (FFmpeg.AutoGen, ABI avcodec-63/avformat-63/avutil-61/swresample-7).
- No encoders/muxers/filters/devices/network/avdevice/avfilter/swscale.
- Corresponding source for this LGPL build is FFmpeg 9.0.2 as identified above; rebuild by applying the configure/options and config.h tweaks listed here.
