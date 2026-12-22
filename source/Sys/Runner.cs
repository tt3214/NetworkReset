using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading;
using NetworkReset.Core;

namespace NetworkReset.Sys
{
    public interface IStepRunner
    {
        /// <summary>Runs every command of a step in order and returns each exit code and output.</summary>
        IReadOnlyList<(int ExitCode, string Output)> Run(StepInfo step);
    }

    /// <summary>Runs the fixed System32 commands of a step. Never uses a shell.</summary>
    public sealed class WindowsStepRunner : IStepRunner
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);

        public IReadOnlyList<(int ExitCode, string Output)> Run(StepInfo step) => RunInOrder(step.Commands, RunOne);

        /// <summary>
        /// Runs commands in order, stopping when one is refused for lack of administrator rights
        /// (observed: ipconfig reports this with exit code 1 and "requires elevation"), so for
        /// example /renew never runs after a refused /release.
        /// </summary>
        public static List<(int ExitCode, string Output)> RunInOrder(IEnumerable<Command> commands, Func<Command, (int, string)> runOne)
        {
            var results = new List<(int, string)>();
            foreach (var command in commands)
            {
                var result = runOne(command);
                results.Add(result);
                if (result.Item1 == 740 || (result.Item2 ?? "").IndexOf("requires elevation", StringComparison.OrdinalIgnoreCase) >= 0) break;
            }
            return results;
        }

        private static (int, string) RunOne(Command command)
        {
            Encoding oem;
            try { oem = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); }
            catch (ArgumentException) { oem = Encoding.Default; }
            var psi = new ProcessStartInfo(command.FullPath, command.Arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = oem,
                StandardErrorEncoding = oem,
            };
            try
            {
                using (var p = Process.Start(psi))
                {
                    var stderr = p.StandardError.ReadToEndAsync();
                    var stdout = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit((int)Timeout.TotalMilliseconds))
                    {
                        try { p.Kill(); } catch (InvalidOperationException) { }
                        return (-1, "Timed out after " + Timeout.TotalSeconds + " seconds.");
                    }
                    p.WaitForExit();
                    return (p.ExitCode, (stdout.Result + "\n" + stderr.Result).Trim());
                }
            }
            catch (Win32Exception ex)
            {
                return (ex.NativeErrorCode == 740 ? 740 : -1, command.Exe + " could not be started.");
            }
        }
    }

    /// <summary>Pretends every command succeeded. Used ONLY with WUH_SAMPLE, for screenshots and tests.</summary>
    public sealed class SampleStepRunner : IStepRunner
    {
        public IReadOnlyList<(int ExitCode, string Output)> Run(StepInfo step)
        {
            Thread.Sleep(250);
            var list = new List<(int, string)>();
            foreach (var c in step.Commands) list.Add((0, "(sample) " + c));
            return list;
        }
    }
}
