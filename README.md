# Snapback

A free Windows app to watch, cut and share game clips.

**[Download the newest version](https://github.com/mitchellberendt-beep/Snapback/releases/latest/download/SnapbackSetup.exe)** for 64-bit Windows 10 or 11. Nothing else has to be installed first.

Windows may say the publisher is unknown. Choose **More info**, then **Run anyway**.

- Watch clips with each sound track on its own button
- Cut, highlight, crop, add effects and transitions
- Render for YouTube, TikTok or Discord
- Your original clips are never changed

[Instructions](GUIDE.md)

## Building it
Needs Windows, the .NET 10 SDK, FFmpeg from Chocolatey (`ffmpeg-full`) and a 64-bit `libmpv-2.dll` in `lib`. Then run `installer\build.ps1`.

## License
GPL 3, see [LICENSE](LICENSE). Snapback includes FFmpeg, mpv and the .NET runtime, which have their own licenses.
