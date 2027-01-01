# AutoPilot Helper for Windows

A small program that lets [AutoPilot](https://workspace.runautopilot.ai) use the programs **you choose** on your own computer.

- **Only chosen programs.** You tick the programs. AutoPilot sees and uses nothing else. Browsers, Windows tools, terminals and password programs cannot be chosen.
- **You stay in control.** A bar with a Stop button shows while AutoPilot works. A button that may save, post, send, pay or delete something waits until you say yes in AutoPilot.
- **No passwords.** Password fields are never read, reported or filled in.
- **No open door.** The helper calls AutoPilot over a secure connection. Nothing can call your computer from outside.
- **No special rights.** It runs with your own rights, only while you are signed in, and never as administrator.

## Use it

1. In AutoPilot, open AI Studio, Web tasks. Under *Programs on your computer*, press *Connect a computer*.
2. Open `AutoPilotHelper.exe` and type the code. Windows 10 and 11 need nothing else installed.
3. Open the program you want AutoPilot to use and tick it in the list.

The program is not signed yet, so Windows shows a warning about an unknown publisher the first time.

To remove it, press *Disconnect this computer* and delete the file. Its settings are in `%APPDATA%\AutoPilot Helper`.

## Build and check

```
dotnet build src/AutoPilotHelper.csproj -c Release -o out
```

`checks/` holds a small sample program and a check that uses the real helper with it on a Windows machine. GitHub runs it after every change.
