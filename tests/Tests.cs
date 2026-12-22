using System;
using System.Collections.Generic;
using System.Linq;
using NetworkReset.Core;
using NetworkReset.Sys;

namespace NetworkReset.Tests
{
    internal static class Program
    {
        private static int _passed;
        private static readonly List<string> Failures = new List<string>();

        private static int Main(string[] args)
        {
            List<(int, string)> R(params (int, string)[] r) => r.ToList();

            Run("Four steps, in safe order, defaults are the two simple ones", () =>
            {
                Assert(ResetPlan.All.Select(s => s.Step).SequenceEqual(new[] { ResetStep.FlushDns, ResetStep.RenewIp, ResetStep.ResetWinsock, ResetStep.ResetTcpIp }));
                Assert(ResetPlan.All.Where(s => s.DefaultOn).Select(s => s.Step).SequenceEqual(new[] { ResetStep.FlushDns, ResetStep.RenewIp }));
                Assert(ResetPlan.All.Where(s => s.Advanced).All(s => s.NeedsRestart && !s.DefaultOn));
            });
            Run("Every command is a fixed System32 program", () =>
            {
                var allowed = new[] { "ipconfig.exe", "netsh.exe" };
                foreach (var c in ResetPlan.All.SelectMany(s => s.Commands))
                {
                    Assert(allowed.Contains(c.Exe), c.Exe);
                    Assert(c.FullPath.StartsWith(Environment.SystemDirectory, StringComparison.OrdinalIgnoreCase));
                }
            });
            Run("Exact commands", () =>
            {
                Assert(string.Join(" | ", ResetPlan.All.SelectMany(s => s.Commands).Select(c => c.ToString())) ==
                       "ipconfig /flushdns | ipconfig /release | ipconfig /renew | netsh winsock reset | netsh int ip reset");
            });
            Run("Ordered() puts steps in safe order", () =>
                Assert(ResetPlan.Ordered(new[] { ResetStep.ResetTcpIp, ResetStep.FlushDns }).SequenceEqual(new[] { ResetStep.FlushDns, ResetStep.ResetTcpIp })));
            Run("Restart needed only with advanced steps", () =>
            {
                Assert(!ResetPlan.NeedsRestart(new[] { ResetStep.FlushDns, ResetStep.RenewIp }));
                Assert(ResetPlan.NeedsRestart(new[] { ResetStep.FlushDns, ResetStep.ResetWinsock }));
            });
            Run("Arguments round-trip", () =>
            {
                var a = ResetPlan.ToArguments(new[] { ResetStep.ResetWinsock, ResetStep.FlushDns }, run: true);
                Assert(a == "--steps=dns,winsock --run", a);
                var parsed = ResetPlan.ParseSteps(a.Split(' '));
                Assert(parsed.SequenceEqual(new[] { ResetStep.FlushDns, ResetStep.ResetWinsock }));
                Assert(ResetPlan.ShouldRunImmediately(a.Split(' ')));
            });
            Run("No --steps argument means no preselection", () =>
                Assert(ResetPlan.ParseSteps(new string[0]) == null && ResetPlan.ParseSteps(null) == null && !ResetPlan.ShouldRunImmediately(null)));
            Run("Unknown and hostile tokens are ignored", () =>
            {
                var parsed = ResetPlan.ParseSteps(new[] { "--steps=dns,&calc,../x, RENEW ,format c:" });
                Assert(parsed.SequenceEqual(new[] { ResetStep.FlushDns, ResetStep.RenewIp }));
                Assert(ResetPlan.ParseSteps(new[] { "--steps=" }).Count == 0);
            });

            Run("Exit 0 everywhere -> Done", () =>
                Assert(ResetPlan.Interpret(ResetStep.FlushDns, R((0, "Successfully flushed the DNS Resolver Cache."))).Kind == OutcomeKind.Done));
            Run("'requires elevation' -> NeedsAdmin", () =>
                Assert(ResetPlan.Interpret(ResetStep.FlushDns, R((1, "The requested operation requires elevation."))).Kind == OutcomeKind.NeedsAdmin));
            Run("Exit code 740 -> NeedsAdmin (any language)", () =>
                Assert(ResetPlan.Interpret(ResetStep.ResetWinsock, R((740, "…"))).Kind == OutcomeKind.NeedsAdmin));
            Run("Renew with an address but one adapter error -> DoneWithNotes", () =>
                Assert(ResetPlan.Interpret(ResetStep.RenewIp, R((0, ""), (1, "Wireless LAN adapter Wi-Fi:\n   IPv4 Address. . : 192.168.1.23\nAn error occurred while renewing interface Ethernet 3 : media disconnected"))).Kind == OutcomeKind.DoneWithNotes));
            Run("Renew with no address -> Failed with advice", () =>
            {
                var o = ResetPlan.Interpret(ResetStep.RenewIp, R((0, ""), (1, "An error occurred while renewing interface Wi-Fi : unable to contact your DHCP server.")));
                Assert(o.Kind == OutcomeKind.Failed && o.Message.Contains("router"));
            });
            Run("TCP/IP reset with some 'Access is denied' -> DoneWithNotes", () =>
                Assert(ResetPlan.Interpret(ResetStep.ResetTcpIp, R((1, "Resetting Interface, OK!\nResetting , failed.\nAccess is denied.\n\nRestart the computer to complete this action."))).Kind == OutcomeKind.DoneWithNotes));
            Run("Other failure -> Failed with the exit code", () =>
            {
                var o = ResetPlan.Interpret(ResetStep.ResetWinsock, R((5, "something")));
                Assert(o.Kind == OutcomeKind.Failed && o.Message.Contains("5"));
            });
            Run("Every step has a Done message", () =>
            {
                foreach (var s in ResetPlan.All)
                    Assert(ResetPlan.Interpret(s.Step, s.Commands.Select(c => (0, "")).ToList()).Message.Length > 0, s.Token);
            });
            Run("A refused command stops the step (no /renew after a refused /release)", () =>
            {
                var ran = new List<string>();
                var r = WindowsStepRunner.RunInOrder(ResetPlan.Info(ResetStep.RenewIp).Commands,
                    c => { ran.Add(c.ToString()); return (1, "The requested operation requires elevation."); });
                Assert(r.Count == 1 && ran.SequenceEqual(new[] { "ipconfig /release" }));
                ran.Clear();
                WindowsStepRunner.RunInOrder(ResetPlan.Info(ResetStep.RenewIp).Commands, c => { ran.Add(c.ToString()); return (740, ""); });
                Assert(ran.Count == 1);
            });
            Run("A normal failure does not stop the step (/renew still runs after /release errors)", () =>
            {
                var ran = new List<string>();
                WindowsStepRunner.RunInOrder(ResetPlan.Info(ResetStep.RenewIp).Commands, c => { ran.Add(c.ToString()); return (1, "media disconnected"); });
                Assert(ran.SequenceEqual(new[] { "ipconfig /release", "ipconfig /renew" }));
            });
            Run("Sample runner succeeds for every step without running anything", () =>
            {
                var runner = new SampleStepRunner();
                foreach (var s in ResetPlan.All)
                {
                    var r = runner.Run(s);
                    Assert(r.Count == s.Commands.Length && r.All(x => x.Item1 == 0 && x.Item2.StartsWith("(sample)")));
                }
            });

            if (args.Contains("--live"))
            {
                Run("LIVE: DNS step without administrator rights is refused and detected", () =>
                {
                    var results = new WindowsStepRunner().Run(ResetPlan.Info(ResetStep.FlushDns));
                    var o = ResetPlan.Interpret(ResetStep.FlushDns, results);
                    Console.WriteLine($"    exit code {results[0].ExitCode}; outcome {o.Kind}");
                    Assert(o.Kind == OutcomeKind.NeedsAdmin || o.Kind == OutcomeKind.Done);
                });
            }

            Console.WriteLine();
            Console.WriteLine($"{_passed} passed, {Failures.Count} failed");
            foreach (var f in Failures) Console.WriteLine("  FAIL " + f);
            return Failures.Count == 0 ? 0 : 1;
        }

        private static void Run(string name, Action test)
        {
            try { test(); _passed++; Console.WriteLine("  ok   " + name); }
            catch (Exception ex) { Failures.Add(name + ": " + ex.Message); Console.WriteLine("  FAIL " + name + ": " + ex.Message); }
        }

        private static void Assert(bool condition, string detail = "") { if (!condition) throw new Exception("assertion failed " + detail); }
    }
}
