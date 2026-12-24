# Network Reset

Runs the standard Windows network repairs, with plain explanations. Part of Windows Utility Hub.

## Repairs
| Repair | Command (System32, full path) | Restart |
|---|---|---|
| Clear the DNS cache | `ipconfig /flushdns` | No |
| Get a new IP address | `ipconfig /release`, then `ipconfig /renew` | No |
| Reset Winsock (advanced) | `netsh winsock reset` | Yes |
| Reset TCP/IP (advanced) | `netsh int ip reset` | Yes |

Only these fixed commands can run. No shell is used, and nothing the user types is passed to a program.

## Administrator rights
On the test PC (Windows 11 26H2), even `ipconfig /flushdns` was refused without elevation
("The requested operation requires elevation", exit code 1). So every repair runs elevated:

1. The app starts as a normal user. The user ticks repairs, selects **Run repairs** and confirms.
2. The app starts an elevated copy with `--steps=dns,renew --run`, and Windows shows its permission prompt.
   Only step names are passed. Unknown names are ignored (unit tested).
3. The elevated copy runs the chosen repairs straight away. The user has already confirmed them in step 1.

A step whose command is refused stops, so `/renew` never runs after a refused `/release`.
**Restart now** asks first, then runs `shutdown /r /t 5`.

## Build and test
```powershell
cd source; dotnet build -c Release       # bin\Release\net48\NetworkReset.exe
cd ..\tests; dotnet run -c Release       # unit tests
dotnet run -c Release -- --live          # also runs the DNS step WITHOUT admin (refused by Windows, no change)
```

## Screenshots
`WUH_SAMPLE=done` ticks every repair and runs a **simulated** runner, so nothing is executed.

## Download and verify
- Download `NetworkReset.exe` and `SHA256.txt` from the [latest release](https://github.com/tt3214/NetworkReset/releases/latest).
- Check the file before running it: `(Get-FileHash .\NetworkReset.exe -Algorithm SHA256).Hash` must equal the value in `SHA256.txt`.
- Or build it yourself from this source with the .NET SDK: `dotnet build source -c Release`, and run the tests with `dotnet run -c Release --project tests`.
- The exe is not code-signed yet, so Windows SmartScreen may warn on first run.

## Repository layout
- `source/`: the app. `tests/`: dependency-free test runner. `docs/`: testing notes. `assets/`: icon and screenshots.
- `shared/`: the window, theme and button code that every NeatExe tool compiles into its exe (an identical copy is in each tool's repository).

## More free Windows tools
Part of **[NeatExe](https://neatexe.com)**, a collection of free, portable Windows tools. See the [full list of tools](https://github.com/tt3214/windows-utility-hub), each open source with checksummed releases.

Tool page with download and checksum: https://neatexe.com/tools/network-reset

## Licence
[MIT](LICENSE).
