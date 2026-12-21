# Vox Studio — voice changer and soundboard for Windows

**[Download for Windows x64](https://github.com/takiato/VoxStudio/releases/latest/download/VoxStudio-Setup.exe)** · [Russian](../README.md) · [Full manual in Russian](README.txt) · [Releases](https://github.com/takiato/VoxStudio/releases)

Change your voice in real time and mix music or sound effects into games, calls and OBS streams. Record a sample in Mixer to compare your voice before and after processing.

![Voice selection and effects, Russian interface](v7.2.0/home.png)
*Choose a voice and adjust pitch and volume. Expand Fine tuning for echo and overdrive.*

Select **RU** next to Help to switch to English. Vox remembers your choice. The desktop pairing screenshot below shows English. The other screenshots show the Russian interface.

## Quick start

1. Run **VoxStudio-Setup.exe**. If VB-CABLE by VB-Audio is missing, select it in setup, approve the Windows prompt and click **Install Driver**. Close the wizard if it offers **Remove Driver**. Restart Windows after installing the driver.
2. Select your physical microphone in Vox. Choose **CABLE Output** as the input in your game, Discord, Telegram, OBS or another app. Keep headphones as the playback device. Check your Windows defaults after installation because Windows may change them.
3. Use **Sound check** to record three seconds of speech and listen on headphones. Click **Go live** and check the input meter in your app.

Silent updates skip driver installation. Run setup manually to add the driver.

## Soundboard and game profiles

Use a radial menu to choose a voice or sound while playing. Assign different actions to the same key in different game profiles.

<table>
<tr><td width="50%"><img src="v7.2.0/actions.png" alt="Quick actions and voice protection, Russian interface" width="100%"></td><td width="50%"><img src="v7.2.0/community.png" alt="Community preset browser, Russian interface" width="100%"></td></tr>
<tr><td>Assign shortcuts and choose which sounds play while a key is held.</td><td>Preview a voice preset and add it to your collection.</td></tr>
</table>

## Phone remote

Connect your PC and phone to the same trusted private network. Click the phone icon next to Settings, select **Show QR code**, scan it and compare the six characters before approving on your PC.

<table>
<tr><td width="75%"><img src="v7.2.0/english.png" alt="Phone pairing in Game Studio" width="100%"></td><td width="25%"><img src="v7.2.0/mobile.png" alt="Phone remote, Russian interface" width="100%"></td></tr>
<tr><td>Pair your phone in Game Studio. Start broadcasting from the PC.</td><td>Switch voices and play sounds from your phone.</td></tr>
</table>

**Local HTTP is unencrypted.** Only allow private network access if Windows prompts you. Never use public Wi-Fi, share the QR code or forward a port. The phone receives preset and sound names, playback status and commands. Audio stays on your PC. One phone may connect for up to four hours. Pairing expires in two minutes. **Disconnect** revokes access.

<details>
<summary>In-game controls, presets and updates</summary>

Under **Game Studio → Actions** assign a shortcut to in-game search. Type part of a name, select with the arrows and press Enter. Esc cancels. Choose **Hold to play** for a sound that already has a shortcut. Use **Game action** to assign different actions to the same key in different game profiles. Borderless or windowed mode is recommended.

Use **Game Studio → Community** to browse presets, preview your Mixer test, save local favorites and submit settings for review. GitHub opens a draft. Review and submit it yourself. No recording is attached.

## Updates

Open **Settings → Updates** to check for versions, view changes, enable notifications or defer for a day. Installing manually reopens Vox. Installing on exit keeps Vox closed.

</details>
