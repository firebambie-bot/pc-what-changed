# What changed on this PC?

"It worked last week." This tool shows what changed on a Windows PC since then: programs, updates, drivers, services, startup apps and settings. The most suspicious changes come first, each with a reason in one sentence.

It is made for support technicians, and for anyone who repairs the family PC or a gaming PC. It is available in English and French.

![The window after a search: three counts, then the changes to check first](docs/window.png)

## Download

1. Download `pc-what-changed.exe` from the [releases page](../../releases).
2. Put it in a folder that you will keep, then open it. There is nothing to install.

The program is not signed yet, so Windows may show a "Windows protected your PC" message or block it. The release page gives the SHA-256 of the file, so you can check that your copy is the right one:

```powershell
Get-FileHash .\pc-what-changed.exe
```

## Use it

**There is a problem now.** Enter the day it started and select **Find what changed**. If there is no snapshot from before the problem, the tool uses what Windows itself remembers (installed programs, updates, drivers, crashes) and says what is missing.

**Everything works.** Take a snapshot now, or tick **Take a snapshot every day**. The next time something breaks, the tool will have a point of comparison and the answer will be much more complete.

**You need help from someone.** Select **Save the report** to get a single HTML file to attach to a ticket or an email. Tick the box next to it to hide the PC name, the user and the IP addresses.

![The HTML report](docs/report.png)

### How changes are ranked

| Level | Meaning |
| --- | --- |
| Check first | This kind of change causes problems more often, or it happened around the time yours started |
| Possible | Look here if the first list explains nothing |
| Probably unrelated | Rarely causes trouble |

The ranking follows written rules, without AI: see [`Ranking.cs`](src/Core/Ranking.cs). A change is a lead, never a proof. Routine changes, such as antivirus definitions, are hidden and counted: see [`NoiseRules.cs`](src/Core/NoiseRules.cs).

## Safety and privacy

- **Read-only.** The tool does not repair, uninstall or modify anything. It writes its own snapshots and settings, and the reports you save. If you turn on the daily snapshot, it also creates one scheduled task, which it deletes when you turn it off.
- **Everything stays on the PC.** No account, no upload, no telemetry.
- **No administrator rights needed.** The report says what could not be read. Without these rights, some scheduled tasks are invisible.
- **No passwords, keys or file contents are collected.** Command lines can contain secrets, so the tool masks the ones it recognises. No filter is perfect: read a report before you send it.
- **Snapshots are not encrypted.** They contain the PC name, the user name and local IP addresses, and are kept in your own user folder. Hiding names applies to exported reports.

## What a snapshot contains

Programs and Store apps with their versions, Windows updates, drivers, services and how they start, startup apps, scheduled tasks, disk space, network settings, and basic hardware.

In our trials, the first snapshot took 6 to 13 seconds and the next ones about 2. A source that takes more than 25 seconds is abandoned and reported (2 minutes for the daily snapshot). If one source fails, the others continue.

Snapshots are compressed JSON files in `%LOCALAPPDATA%\PcWhatChanged\snapshots`. The latest 90 are kept.

## Command line

The same file works in a terminal:

```powershell
.\pc-what-changed.exe snapshot
.\pc-what-changed.exe compare
.\pc-what-changed.exe report --since 2026-01-31 --anonymous
.\pc-what-changed.exe daily on
.\pc-what-changed.exe --help
```

`compare --json` gives a result that a script can read.

## Known limits

- Tested automatically on Windows 11 25H2 (on Arm, through emulation) and Windows Server 2025. **Not tested yet on Windows 10.**
- On Windows 10 and older versions of Windows 11, a black window may appear for a moment when the program opens or takes its daily snapshot.
- If you move the program, turn the daily snapshot on again.
- A change made and undone between two snapshots is not seen.

## Remove it

Clear **Take a snapshot every day**, then delete the program and the folder `%LOCALAPPDATA%\PcWhatChanged`. Windows may also keep components of the program in `%TEMP%\.net\pc-what-changed`, which can be deleted.

## Build it

With the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), on Windows or Linux:

```bash
dotnet test tests/Core.Tests
dotnet publish src/App -c Release -o artifacts
```

| Folder | Role |
| --- | --- |
| `src/Collect` | Reads the PC |
| `src/Core` | Compares, ranks, hides noise, writes the report. No Windows dependency, covered by unit tests |
| `src/App` | Window and command line |
| `tests/e2e` | Real trials on disposable Windows machines. They change the machine: do not run them on your own PC |

What comes next is in the [roadmap](ROADMAP.md).

## Licence

[MIT](LICENSE). The program includes the .NET runtime, under its own licences: see `THIRD-PARTY-NOTICES.txt` on the releases page.
