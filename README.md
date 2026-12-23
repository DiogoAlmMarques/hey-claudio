# Hey Claudio

![You say Hey Claudio, the green icon by the clock hears it, and your chat opens with the call started](docs/how-it-works.png)

Say **"Hey Claudio"** to your Windows PC and it starts a voice call with Claude. No clicking.

It is a small app that sits next to the clock and waits for that phrase. When it hears it, it opens your chosen chat in the Claude desktop app and presses the voice button for you.

*Unofficial hobby project. Not made or endorsed by Anthropic.*

## What you need

- Windows 11
- The Claude desktop app, set to English, with voice mode available on your account
- The English (US) speech recognizer that comes with English Windows

## Set it up

1. **Download** the HeyClaudio zip from the [latest release](https://github.com/DiogoAlmMarques/hey-claudio/releases/latest) and unzip it.
2. **Pick the chat it should open.** Open that chat on claude.ai and copy the last part of its address, after `/chat/`. Paste it into a new file called `chat.txt` in the project folder.
3. **Run** `HeyClaudio.exe`. A green icon appears next to the clock. Windows may warn that it doesn't recognize the app, because it isn't signed.
4. Say "Hey Claudio".

**Prefer to build it yourself?** Download the code instead (green **Code** button, then **Download ZIP**), open PowerShell in the folder and run this. It uses the compiler that is already in Windows, so there is nothing to install.

```
powershell -ExecutionPolicy Bypass -File build.ps1
```

## What you can say

| Say | What happens |
|---|---|
| "Hey Claudio" or "Hey Claude" | Opens your chat and starts the call |
| "Claudio" | The same, but only with sensitivity on Easy |
| "Back to Claude", "go back to the assistant", "volta para o assistente" | Returns to your chat from any other one |

During a call, "Hey Claudio" is ignored, so ordinary talk can't pull you out of it. The "back to Claude" phrases still work.

## Settings

Right-click the green icon:

- **Microphone**: which input it listens to. It starts on the Windows default.
- **Sensitivity**: Easy if it misses you, Strict if it goes off by accident.
- **Pause listening**: lets go of the microphone.
- **Start with Windows**
- **Exit**

## Opening other chats

Create `topics.txt` with one chat per line, as `Name|chat ID`. Then this opens that chat and starts the call:

```
HeyClaudio.exe --call Name
```

## Privacy

- Your voice is recognized on your own PC. The app does not send audio anywhere.
- It saves audio only if you run it with `--record`.
- `log.txt` keeps times and match scores, not what you said.
- Once a call starts, Claude hears you as in any normal voice call.

## If something goes wrong

- **It never hears you**: check the microphone in the menu, then try Easy.
- **It hears you but no call starts**: Claude may still be answering, or a call may already be open.
- **It stopped working after a Claude update**: the voice button may have a new name. Change it in `StartCall` in `HeyClaudio.cs`.
- **Playing online games**: the app sends nothing to games, but no anti-cheat company has approved it. Exit it first to be safe.

## The code

| File | What it does |
|---|---|
| `HeyClaudio.cs` | The icon and menu, and opening the call |
| `Mic.cs` | Listens to the microphone and skips silence |
| `Wake.cs` | The phrases and how they are pronounced |
| `Topics.cs` | The list of other chats |

## Author

Made by **Diogo Marques**: [github.com/DiogoAlmMarques](https://github.com/DiogoAlmMarques)

## License

[MIT](LICENSE). You can use, change and share it freely.
