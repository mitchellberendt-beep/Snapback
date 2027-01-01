# Snapback

A free Windows app to watch, cut and share game clips.

**[Download the newest version](https://github.com/mitchellberendt-beep/Snapback/releases/latest/download/SnapbackSetup.exe)** for 64-bit Windows 10 or 11. Nothing else has to be installed first.

Windows may say the publisher is unknown. Choose **More info**, then **Run anyway**.

- Watch clips with each sound track on its own button
- Cut, highlight, crop, add effects and transitions
- Record your voice right on the timeline, with or without a video
- Show only the View tab or only the Edit tab, if you just need one
- Render for YouTube, TikTok or Discord, as MP3 or WAV, or with your own settings
- Your original clips are never changed

Switching voice, game and chat separately only works if the clip was recorded with separate audio tracks. The [instructions](GUIDE.md#separate-voice-game-and-chat-in-obs) show how to set that up in OBS.

[Instructions](GUIDE.md)

## Building it
Needs Windows, the .NET 10 SDK, FFmpeg from Chocolatey (`ffmpeg-full`) and a 64-bit `libmpv-2.dll` in `lib`. Then run `installer\build.ps1`.

## License
GPL 3, see [LICENSE](LICENSE). Snapback includes FFmpeg, mpv and the .NET runtime, which have their own licenses.
