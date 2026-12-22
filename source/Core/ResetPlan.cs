using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NetworkReset.Core
{
    public enum ResetStep { FlushDns, RenewIp, ResetWinsock, ResetTcpIp }

    public sealed class Command
    {
        public Command(string exe, string arguments) { Exe = exe; Arguments = arguments; }
        /// <summary>File name in System32 (always run by full path).</summary>
        public string Exe { get; }
        public string Arguments { get; }
        public string FullPath => Path.Combine(Environment.SystemDirectory, Exe);
        public override string ToString() => Path.GetFileNameWithoutExtension(Exe) + " " + Arguments;
    }

    public sealed class StepInfo
    {
        public ResetStep Step { get; set; }
        public string Token { get; set; } = "";
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public bool NeedsRestart { get; set; }
        public bool Advanced { get; set; }
        public bool DefaultOn { get; set; }
        public Command[] Commands { get; set; } = new Command[0];
    }

    public enum OutcomeKind { Done, DoneWithNotes, Failed, NeedsAdmin }

    public sealed class StepOutcome
    {
        public OutcomeKind Kind { get; set; }
        public string Message { get; set; } = "";
    }

    /// <summary>
    /// The repairs Network Reset can run. Only these fixed commands exist: nothing typed by the
    /// user, and nothing from the command line except step names, is ever passed to a program.
    /// All of them need administrator rights on current Windows versions (observed: even
    /// "ipconfig /flushdns" reports "The requested operation requires elevation").
    /// </summary>
    public static class ResetPlan
    {
        public const string StepsArgument = "--steps=";
        public const string RunArgument = "--run";

        public static readonly IReadOnlyList<StepInfo> All = new[]
        {
            new StepInfo
            {
                Step = ResetStep.FlushDns, Token = "dns", DefaultOn = true,
                Title = "Clear the DNS cache",
                Description = "Forgets stored website addresses, so old or wrong ones are looked up again.",
                Commands = new[] { new Command("ipconfig.exe", "/flushdns") },
            },
            new StepInfo
            {
                Step = ResetStep.RenewIp, Token = "renew", DefaultOn = true,
                Title = "Get a new IP address",
                Description = "Asks the router for a fresh address. The connection drops for a few seconds.",
                Commands = new[] { new Command("ipconfig.exe", "/release"), new Command("ipconfig.exe", "/renew") },
            },
            new StepInfo
            {
                Step = ResetStep.ResetWinsock, Token = "winsock", Advanced = true, NeedsRestart = true,
                Title = "Reset Winsock",
                Description = "Repairs Windows' network settings that some VPN, security or old network programs can damage.",
                Commands = new[] { new Command("netsh.exe", "winsock reset") },
            },
            new StepInfo
            {
                Step = ResetStep.ResetTcpIp, Token = "tcpip", Advanced = true, NeedsRestart = true,
                Title = "Reset TCP/IP",
                Description = "Puts the core internet settings back to Windows defaults. Manually set (static) IP addresses are removed.",
                Commands = new[] { new Command("netsh.exe", "int ip reset") },
            },
        };

        public static StepInfo Info(ResetStep step) => All.First(s => s.Step == step);

        public static bool NeedsRestart(IEnumerable<ResetStep> steps) => steps.Any(s => Info(s).NeedsRestart);

        /// <summary>Steps in their fixed, safe order, whatever order they were chosen in.</summary>
        public static List<ResetStep> Ordered(IEnumerable<ResetStep> steps) =>
            All.Select(s => s.Step).Where(steps.Contains).ToList();

        /// <summary>For restarting as administrator: e.g. "--steps=dns,renew --run".</summary>
        public static string ToArguments(IEnumerable<ResetStep> steps, bool run) =>
            StepsArgument + string.Join(",", Ordered(steps).Select(s => Info(s).Token)) + (run ? " " + RunArgument : "");

        /// <summary>Reads only known step names; anything else on the command line is ignored.</summary>
        public static List<ResetStep> ParseSteps(string[] args)
        {
            var arg = (args ?? new string[0]).FirstOrDefault(a => a.StartsWith(StepsArgument, StringComparison.OrdinalIgnoreCase));
            if (arg == null) return null;
            var tokens = arg.Substring(StepsArgument.Length).Split(',').Select(t => t.Trim().ToLowerInvariant());
            return Ordered(All.Where(s => tokens.Contains(s.Token)).Select(s => s.Step));
        }

        public static bool ShouldRunImmediately(string[] args) =>
            (args ?? new string[0]).Any(a => string.Equals(a, RunArgument, StringComparison.OrdinalIgnoreCase));

        /// <summary>Turns a command's exit code and output into a result. Output text is English on English Windows only, so exit codes decide first.</summary>
        public static StepOutcome Interpret(ResetStep step, IReadOnlyList<(int ExitCode, string Output)> results)
        {
            var output = string.Join("\n", results.Select(r => r.Output ?? ""));
            if (results.Any(r => r.ExitCode == 740) || output.IndexOf("requires elevation", StringComparison.OrdinalIgnoreCase) >= 0)
                return new StepOutcome { Kind = OutcomeKind.NeedsAdmin, Message = "Needs administrator permission." };
            if (results.All(r => r.ExitCode == 0))
                return new StepOutcome { Kind = OutcomeKind.Done, Message = DoneMessage(step) };
            switch (step)
            {
                case ResetStep.RenewIp when results.Last().ExitCode != 0 && output.IndexOf("IPv4", StringComparison.OrdinalIgnoreCase) >= 0:
                    return new StepOutcome
                    {
                        Kind = OutcomeKind.DoneWithNotes,
                        Message = "A new address was received. Some other adapters (usually disconnected ones) could not be renewed.",
                    };
                case ResetStep.RenewIp:
                    return new StepOutcome
                    {
                        Kind = OutcomeKind.Failed,
                        Message = "No new address was received. Check the cable or Wi-Fi connection and restart the router.",
                    };
                case ResetStep.ResetTcpIp when output.IndexOf("restart", StringComparison.OrdinalIgnoreCase) >= 0:
                    // netsh often reports "Access is denied" for a few protected settings while resetting the rest.
                    return new StepOutcome
                    {
                        Kind = OutcomeKind.DoneWithNotes,
                        Message = "Reset. Windows could not change a few protected settings, which is normal. Restart to finish.",
                    };
                default:
                    return new StepOutcome { Kind = OutcomeKind.Failed, Message = "Windows reported a problem (code " + results.Last().ExitCode + "). See Copy details." };
            }
        }

        private static string DoneMessage(ResetStep step)
        {
            switch (step)
            {
                case ResetStep.FlushDns: return "The DNS cache was cleared.";
                case ResetStep.RenewIp: return "A new IP address was received.";
                case ResetStep.ResetWinsock: return "Winsock was reset. Restart to finish.";
                default: return "TCP/IP was reset. Restart to finish.";
            }
        }
    }
}
