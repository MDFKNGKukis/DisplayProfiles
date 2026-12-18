# Display Profiles

**A display profile for each game. Your desktop settings back when you quit.**

Give Counter-Strike 2 a brighter image, use a different saturation level for VALORANT, and return to your everyday Desktop or Multimedia profile after the last game closes. Display Profiles switches settings on the selected display while it runs in the Windows system tray.

[Download for Windows x64](https://github.com/MDFKNGKukis/DisplayProfiles/releases/latest) · [Release notes](CHANGELOG.md) · [Report an issue](https://github.com/MDFKNGKukis/DisplayProfiles/issues/new/choose)

![Display Profiles showing a default Desktop profile alongside profiles for Counter-Strike 2, VALORANT and Forza Horizon 5](docs/screenshots/home.png)

## Your first game rule

1. **Extract the full portable ZIP** from the [latest release](https://github.com/MDFKNGKukis/DisplayProfiles/releases/latest). Keep the folder together and open `DisplayProfiles.exe`. The .NET runtime is included.
2. **Save your desktop settings.** Select a display, click **New profile**, name it **Desktop** or **Multimedia**, and check the settings you want restored. Click **Save**.
3. **Create a game profile** on the same display. Use the live sliders to tune brightness or color. Click **Save** to return to your current settings.
4. In **Rules & shortcuts**, choose your desktop profile under **Default profile**. Select **Add rule**, browse to the game's executable and choose its profile.
5. Set the trigger to **While running** and choose **Default profile** for when all rules stop matching. Save the rule and turn on **Enable rules**. Keep Display Profiles running.

![Rules for cs2.exe and VALORANT with Desktop selected as the default profile](docs/screenshots/rules.png)

| What you do | What happens |
| --- | --- |
| Launch a game with a matching rule | Its display profile takes effect after detection. |
| Alt+Tab out of the game | **While running** keeps its settings. Choose **Foreground only** if you want switching when focus changes. |
| Run two matching games | The highest priority wins. The foreground game breaks a tie. |
| Quit the last matching game | The last active rule restores your chosen default or the previous settings, depending on its exit option. |

Use the game's own executable. A launcher can stay open after you stop playing and keep a rule active. **Preferences → Start with Windows** makes automatic switching available after sign-in.

## Fine-tune your setup

![Editing a Counter-Strike 2 profile with live brightness and AMD saturation controls](docs/screenshots/editor.png)

- **Preview changes.** Try a saved profile for 15 seconds and keep or revert it. Optional smooth transitions apply to supported laptop brightness and SDR color controls.
- **Choose your controls.** Use Windows brightness on supported laptops, NVIDIA Digital Vibrance or AMD saturation on compatible outputs, and DDC/CI settings on supported monitors.
- **Switch manually.** Use global shortcuts to apply a specific profile, cycle through profiles or return to your default.
- **Customize the interface.** Choose Graphite, Porcelain, Copper or OLED and adjust the background and accent colors. The app uses Spanish on Spanish-language Windows installations and English otherwise.

Screenshots show the OLED theme with simulated hardware and example rules. Controls depend on the display, active video output, driver and color mode. On a hybrid laptop, the GPU connected to the panel can differ from the GPU rendering the game. For external RGB controls, check DDC/CI, turn off the monitor's Game Mode and select User color temperature where available.

## Updates and local data

Display Profiles checks GitHub once each time the app starts, including in the system tray. **Update** turns your accent color when a newer stable release is available. Use **Check for updates** to refresh manually. Installation always requires confirmation. Compatible updates reuse the installed runtime.

Public builds check anonymously. Private reviewers can use a separately configured local GitHub CLI session or download the full portable ZIP while signed in. If you used a higher-numbered test build, exit it from the tray and launch the official portable from a new folder.

Profiles, rules and history stay in `%LOCALAPPDATA%\DisplayProfiles`. Close the app before backing up this folder. Review diagnostic exports for identifying information before sharing.

[Update guide](docs/Updates.md) · [Security](SECURITY.md) · [Third-party notices](docs/Third-party.md) · [Optional PayPal support](docs/Support.md)

## Contributors

[MDFKNGKukis](https://github.com/MDFKNGKukis) created the project, defines how it works and tests it on real hardware. [OpenAI Codex](https://openai.com/codex/) contributed to the implementation, automated tests and documentation as an AI coding assistant.

## Build from source

On Windows x64, run the following from the repository root in Windows PowerShell.

```powershell
.\scripts\Build.ps1
```

The build script prepares a local .NET SDK, runs automated checks and writes the portable app to `dist/portable`. A signing key is only needed to produce signed update packages. See the [release guide](docs/Updates.md) for versioning and additional tests.
