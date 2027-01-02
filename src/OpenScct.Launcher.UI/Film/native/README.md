# The film's decoder

[dav1d](https://code.videolan.org/videolan/dav1d) 1.5.5, the AV1 decoder of VideoLAN, under the BSD 2-Clause licence
([LICENSE-dav1d.txt](LICENSE-dav1d.txt)). VideoLAN publishes only the source, so these files are our own build of it:

| File | Bytes | SHA-256 |
| --- | --- | --- |
| `win-x64/dav1d.dll` | 1437184 | `197fa4d7d12b1df9081d53af0ef5d62fd4948bcb6b1168a4294251cba6ca629f` |
| `linux-x64/libdav1d.so` | 1297672 | `096bb9ef01519cdf67efd34670f9c5a2afc2728c333b92aa9ce95dbffad7aed1` |

- Source: `https://downloads.videolan.org/pub/videolan/dav1d/1.5.5/dav1d-1.5.5.tar.xz`, SHA-256
  `ca96b1d0ba3f01f55de7231d775892b64994ba061aaeeaaa4f662a390b3abf9e`, unchanged.
- [`build-dav1d.ps1`](../../../../tools/launcher-film/build-dav1d.ps1) builds both again on a Windows PC and compares the hashes.
- They decode 10-bit film only and export only the eight functions `FilmDecoder.cs` calls.
- The Linux library needs glibc 2.14 or later. The Windows one needs Windows 10.
- A program that shows the film imports `Film.targets`, which puts the right one beside it.
