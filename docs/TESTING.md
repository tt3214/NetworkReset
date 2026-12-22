# Network Reset: testing record

Only results that were actually observed are recorded here.

> The repairs were deliberately **not** run on the development PC: they would interrupt its network
> and the Winsock and TCP/IP resets need a restart. They must be tested on a spare PC (see "Not yet tested").

## Environment
| | |
|---|---|
| OS | Windows 11 Home 26H2 (build 26300) |
| Date | 2026-12-20 |
| Rights | Standard (not elevated) process |

## Automated tests
`cd tests; dotnet run -c Release -- --live`: 20 passed, 0 failed.
- 19 unit tests: step order and defaults, only fixed System32 commands, exact command lines, step-argument
  round-trip, hostile argument tokens ignored, result interpretation (done, elevation needed by message or by
  exit code 740, renew partly failed, renew failed, TCP/IP reset with "Access is denied", other failures),
  stopping after a refused command, the simulated runner.
- Live: the DNS step was run **without** administrator rights. Windows refused it (exit code 1,
  "The requested operation requires elevation") and the app classified it as "needs administrator". Nothing was changed.

## Observations that shaped the design
- `ipconfig /flushdns` requires elevation on this Windows build, so every repair runs elevated.
- `DnsFlushResolverCache` (dnsapi.dll) and `Clear-DnsClientCache` returned success without elevation,
  but their effect could not be checked without administrator rights, so they are not used.

## Manual checks
- [x] Start screen in light and dark mode: defaults ticked, commands shown, administrator hint (2026-12-20).
- [x] Simulated run (`WUH_SAMPLE=done`): results, Copy details and Restart now appear (2026-12-20).

## Not yet tested (needs a spare PC)
- [ ] Run repairs → Windows permission prompt → the elevated copy runs the chosen repairs.
- [ ] Saying No to the permission prompt shows "Nothing was changed".
- [ ] Each real repair: clear DNS, new IP address (with Wi-Fi and with Ethernet), Winsock reset, TCP/IP reset.
- [ ] Restart now.
- [ ] Non-English Windows (results rely on exit codes, plus English text for some special cases).
- [ ] Windows 10. High DPI (150 % and above).
