# Licensing

## RipVerify (application)

RipVerify is licensed under the **MIT License** (provisional). The full text is
in `LICENSE.txt` at the repository root.

- Copyright (c) 2026 RipVerify contributors.
- "Provisional" means the license may change before the first public stable
  release; the shipped artifact always includes the current `LICENSE.txt`.

## FFmpeg (bundled native libraries)

RipVerify ships the shared FFmpeg audio libraries under `ffmpeg\` and links
against them in-process through **FFmpeg.AutoGen**. The application does not
ship or invoke `ffmpeg.exe`.

- Version: `9.0.2` (official release tarball; minimal audio-only build, Windows x86-64).
- Libraries: `avcodec-63.dll`, `avformat-63.dll`, `avutil-61.dll`,
  `swresample-7.dll`.
- License: **LGPL v2.1 or later**.
- Binary source (provenance): <https://ffmpeg.org/releases/ffmpeg-9.0.2.tar.xz>.
- Source tarball SHA256: `8C3850283EB25FA026482078A04051E0BE17347B09EF81A0849BEC15A96E002E`.
- Corresponding source code: <https://github.com/FFmpeg/FFmpeg/tree/n9.0.2>.
- Build host/toolchain: Windows x86-64, MSYS2 UCRT64, GCC 16.2.0, NASM 3.02;
  built 2026-11-14.
- DLL SHA256:
  - `avcodec-63.dll`: `06005A57D8486BE91BC46AA04175F59F02B899A7FC9E4F85CED289C5F8BEF5FF`
  - `avformat-63.dll`: `7B32682839790A9D1671B83A8EF0C5CB699DDF73ED78B1CA1C039C9FE8D922AC`
  - `avutil-61.dll`: `77EA13A3BAEA824E7EACB703574739189474CF4318EE70CE41AD33EC691BAAD8`
  - `swresample-7.dll`: `95FA3D6A47106C461DAB96FAB976EEC6EFBC40F8DE67884A92912FDA48296520`
- Build recipe and exact configure flags: `build/ffmpeg/README-ffmpeg.txt`.
- License text: `build/ffmpeg/LICENSE.txt` (GNU LGPL v2.1, also installed next
  to the libraries).

This is a custom minimal build, not a BtbN/Gyan binary. BtbN and Gyan do not
publish an audio-only LGPL shared variant. The build enables only the file
protocol and the FLAC, WAV, APE, WavPack and MP3 demuxers/decoders plus PCM
variants required by RipVerify. It excludes GPL-only components and does not
include video, encoders, muxers, filters, or command-line programs. The
generated `config.h` disables `HAVE_CLOCK_GETTIME` and `HAVE_NANOSLEEP` so the
libraries use FFmpeg's Windows fallbacks and do not require
`libwinpthread-1.dll`.

Exact configure flags:

```text
./configure --prefix=... \
  --disable-static --enable-shared \
  --disable-everything --disable-autodetect \
  --disable-programs --disable-doc --disable-debug --disable-network \
  --disable-avdevice --disable-avfilter --disable-swscale \
  --disable-encoders --disable-muxers --disable-filters \
  --disable-hwaccels --disable-devices \
  --enable-protocol=file \
  --enable-demuxer=flac,wav,ape,wv,mp3 \
  --enable-decoder=flac,ape,wavpack,mp3,mp3float,pcm_u8,pcm_s8,pcm_s16le,pcm_s16be,pcm_s24le,pcm_s24be,pcm_s32le,pcm_s32be,pcm_f32le,pcm_f32be,pcm_f64le,pcm_f64be,pcm_alaw,pcm_mulaw \
  --enable-parser=mpegaudio \
  --extra-cflags=-O2 --extra-ldflags=-s
```

After configure, `HAVE_CLOCK_GETTIME` and `HAVE_NANOSLEEP` are set to `0` in the
generated `config.h`, then `make -j8 && make install` is run.

Because RipVerify dynamically links to FFmpeg under the LGPL, the complete
corresponding source is the official FFmpeg 9.0.2 tarball above. RipVerify does
not modify the FFmpeg source code. Users may replace the bundled libraries with
compatible LGPL shared builds of their choice.

## CUETools

RipVerify can invoke the user-supplied `CUETools.Console.exe`. CUETools is
**not bundled or redistributed**. It is licensed under the GPL; users install it
separately and remain responsible for complying with its license.

## AccurateRip and CUETools Database (CTDB)

AccurateRip and CTDB results are obtained through CUETools. RipVerify does not
redistribute their data or code. Use of these databases is subject to their
respective terms published by their operators.

## MusicBrainz

Origin searches use the public MusicBrainz web service. RipVerify does not
redistribute MusicBrainz data. Requests identify the application and are
rate-limited by the service terms.

## Code signing

The current installer is **not code-signed**. Windows SmartScreen may warn on
first run. Signing certificates are not part of this phase; add Authenticode
signing to `build/scripts/publish.ps1` and `ISCC` invocation before public
distribution.
