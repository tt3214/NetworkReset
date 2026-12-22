using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using NetworkReset.Core;
using NetworkReset.Sys;
using WUH.Shared;

namespace NetworkReset.UI
{
    public sealed class MainForm : UtilityForm
    {
        private const string AppName = "Network Reset";
        private readonly StatusPanel _status;
        private readonly Dictionary<ResetStep, StepRow> _rows = new Dictionary<ResetStep, StepRow>();
        private readonly Button _runButton;
        private readonly Button _copyButton;
        private readonly Button _restartButton;
        private readonly Label _adminHint;
        private readonly bool _runImmediately;
        private readonly bool _sample;
        private readonly StringBuilder _log = new StringBuilder();
        private bool _running;

        public MainForm(string[] args) : base(AppName, "Fixes common network problems with the standard Windows repairs.", 460)
        {
            _sample = Environment.GetEnvironmentVariable("WUH_SAMPLE") == "done";
            var preselected = ResetPlan.ParseSteps(args);
            _runImmediately = (ResetPlan.ShouldRunImmediately(args) && Elevation.IsElevated && preselected?.Count > 0) || _sample;

            _status = NewStatusPanel();
            _status.Margin = new Padding(0, 0, 0, S(12));
            _status.Show(StatusKind.Info, "Choose the repairs to run.",
                "Start with the first two. Use the advanced repairs if the problem continues.");
            Root.Controls.Add(_status);

            var list = new TableLayoutPanel
            {
                ColumnCount = 1,
                AutoSize = true,
                BackColor = Theme.Surface,
                Padding = new Padding(S(12), S(8), S(12), S(8)),
                Margin = new Padding(0, 0, 0, S(8)),
                MinimumSize = new Size(ContentWidth, 0),
            };
            foreach (var info in ResetPlan.All)
            {
                var row = new StepRow(Theme, info, ContentWidth - S(24), UiScale);
                row.Checked = _sample || (preselected != null ? preselected.Contains(info.Step) : info.DefaultOn);
                row.CheckedChanged += (s, e) => UpdateButtons();
                _rows[info.Step] = row;
                list.Controls.Add(row);
            }
            Root.Controls.Add(list);

            _adminHint = HintLabel(Elevation.IsElevated
                ? "Running as administrator."
                : "Windows will ask for administrator permission when you select Run repairs.");
            _adminHint.Margin = new Padding(0, 0, 0, S(12));
            Root.Controls.Add(_adminHint);

            _runButton = PrimaryButton("Run repairs", 120);
            _copyButton = SecondaryButton("Copy details", 112);
            _restartButton = SecondaryButton("Restart now", 112);
            var close = SecondaryButton("Close");
            _copyButton.Visible = false;
            _restartButton.Visible = false;
            _runButton.Click += async (s, e) => await ConfirmAndRunAsync();
            _copyButton.Click += (s, e) => CopyDetails();
            _restartButton.Click += (s, e) => RestartPc();
            close.Click += (s, e) => Close();
            Root.Controls.Add(ButtonRow(close, _runButton, _restartButton, _copyButton));
            Root.Controls.Add(FooterLabel(
                "Version " + Version + "  ·  Runs only the Windows commands shown under each repair. " +
                "Nothing is installed or sent over the internet."));
            CancelButton = close;
            UpdateButtons();
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_runImmediately) await RunAsync(); // confirmed in the first window, before the Windows permission prompt
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_running && e.CloseReason == CloseReason.UserClosing)
            {
                MessageBox.Show(this, "Please wait until the current repair finishes.", AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                e.Cancel = true;
            }
            base.OnFormClosing(e);
        }

        private List<ResetStep> Selected => ResetPlan.Ordered(_rows.Where(r => r.Value.Checked).Select(r => r.Key));

        private void UpdateButtons() => _runButton.Enabled = !_running && Selected.Count > 0;

        private async Task ConfirmAndRunAsync()
        {
            var steps = Selected;
            if (steps.Count == 0) return;
            var text = new StringBuilder("Run these repairs?\n\n");
            foreach (var s in steps) text.Append("•  ").Append(ResetPlan.Info(s).Title).Append('\n');
            text.Append("\nThe network connection may drop for a few seconds.");
            if (ResetPlan.NeedsRestart(steps)) text.Append("\nThe PC must be restarted afterwards to finish.");
            if (steps.Contains(ResetStep.ResetTcpIp)) text.Append("\n\nReset TCP/IP removes manually set (static) IP addresses and DNS servers.");
            if (MessageBox.Show(this, text.ToString(), AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            if (!Elevation.IsElevated)
            {
                // Hand the chosen steps (names only) to an elevated copy, which runs them straight away.
                if (Elevation.RestartElevated(ResetPlan.ToArguments(steps, run: true)))
                    Close();
                else
                    _status.Show(StatusKind.Warning, "Nothing was changed.", "Administrator permission was not given, so the repairs did not run.");
                return;
            }
            await RunAsync();
        }

        private async Task RunAsync()
        {
            var steps = Selected;
            IStepRunner runner = _sample ? (IStepRunner)new SampleStepRunner() : new WindowsStepRunner();
            _running = true;
            UpdateButtons();
            foreach (var row in _rows.Values) row.Enabled = false;
            foreach (var s in steps) _rows[s].SetState(StepStatus.Waiting, "Waiting…");
            _status.Show(StatusKind.Progress, "Running repairs…", "Please wait. This can take up to a minute.");
            _log.Clear();
            _log.AppendLine("Network Reset " + Version + ", " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));

            var outcomes = new List<StepOutcome>();
            foreach (var step in steps)
            {
                var info = ResetPlan.Info(step);
                _rows[step].SetState(StepStatus.Running, "Running…");
                var results = await Task.Run(() => runner.Run(info));
                var outcome = ResetPlan.Interpret(step, results);
                outcomes.Add(outcome);
                _rows[step].SetState(outcome.Kind == OutcomeKind.Done ? StepStatus.Done
                    : outcome.Kind == OutcomeKind.DoneWithNotes ? StepStatus.Warn : StepStatus.Failed, outcome.Message);
                _log.AppendLine().AppendLine("== " + info.Title + ": " + outcome.Kind);
                for (var i = 0; i < results.Count && i < info.Commands.Length; i++)
                    _log.AppendLine("> " + info.Commands[i] + "  (exit " + results[i].ExitCode + ")").AppendLine(results[i].Output);
            }

            _running = false;
            foreach (var row in _rows.Values) row.Enabled = true;
            UpdateButtons();
            _copyButton.Visible = true;
            var failed = outcomes.Count(o => o.Kind == OutcomeKind.Failed || o.Kind == OutcomeKind.NeedsAdmin);
            var restart = ResetPlan.NeedsRestart(steps) && outcomes.Any(o => o.Kind == OutcomeKind.Done || o.Kind == OutcomeKind.DoneWithNotes);
            if (failed == 0)
                _status.Show(StatusKind.Success, restart ? "Repairs finished. Restart the PC to complete them." : "Repairs finished.",
                    restart ? "Save your work, then select Restart now." : "Check whether the problem is fixed. If not, try the advanced repairs.");
            else
                _status.Show(StatusKind.Warning, failed + " of " + outcomes.Count + " repairs did not complete.",
                    "Select Copy details to see what Windows reported." + (restart ? " Restart the PC to finish the others." : ""));
            _restartButton.Visible = restart;
        }

        private void CopyDetails()
        {
            try
            {
                Clipboard.SetText(_log.ToString());
                _copyButton.Text = "Copied";
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
            }
        }

        private void RestartPc()
        {
            if (MessageBox.Show(this, "Restart the PC now?\n\nSave your work in other programs first.", AppName,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            if (_sample) return;
            try
            {
                Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/r /t 5")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
                Close();
            }
            catch (System.ComponentModel.Win32Exception)
            {
                _status.Show(StatusKind.Error, "The restart could not be started.", "Restart from the Start menu instead.");
            }
        }

        private enum StepStatus { Idle, Waiting, Running, Done, Warn, Failed }

        /// <summary>A checkbox, title, explanation, the exact Windows command, and a result line.</summary>
        private sealed class StepRow : TableLayoutPanel
        {
            private readonly Theme _theme;
            private readonly CheckBox _check;
            private readonly Label _result;

            public StepRow(Theme theme, StepInfo info, int width, float scale)
            {
                _theme = theme;
                ColumnCount = 1;
                AutoSize = true;
                Margin = new Padding(0, (int)(4 * scale), 0, (int)(6 * scale));
                _check = new CheckBox
                {
                    Text = info.Title + (info.Advanced ? "   (advanced)" : ""),
                    AutoSize = true,
                    Font = new Font("Segoe UI Semibold", 9.75f),
                    ForeColor = theme.Text,
                    Margin = Padding.Empty,
                    UseMnemonic = false,
                };
                Controls.Add(_check);
                var indent = (int)(20 * scale);
                Controls.Add(new Label
                {
                    Text = info.Description + (info.NeedsRestart ? " Needs a restart." : ""),
                    AutoSize = true,
                    MaximumSize = new Size(width - indent, 0),
                    ForeColor = theme.MutedText,
                    Font = new Font("Segoe UI", 8.75f),
                    Margin = new Padding(indent, 0, 0, 0),
                    UseMnemonic = false,
                });
                Controls.Add(new Label
                {
                    Text = "Runs: " + string.Join(", then ", info.Commands.Select(c => c.ToString())),
                    AutoSize = true,
                    ForeColor = theme.MutedText,
                    Font = new Font("Consolas", 8.5f),
                    Margin = new Padding(indent, (int)(1 * scale), 0, 0),
                    UseMnemonic = false,
                });
                _result = new Label
                {
                    AutoSize = true,
                    MaximumSize = new Size(width - indent, 0),
                    Font = new Font("Segoe UI Semibold", 8.75f),
                    Margin = new Padding(indent, (int)(2 * scale), 0, 0),
                    Visible = false,
                    UseMnemonic = false,
                };
                Controls.Add(_result);
                _check.CheckedChanged += (s, e) => CheckedChanged?.Invoke(this, e);
            }

            public event EventHandler CheckedChanged;

            public bool Checked
            {
                get => _check.Checked;
                set => _check.Checked = value;
            }

            public new bool Enabled
            {
                get => _check.Enabled;
                set => _check.Enabled = value;
            }

            public void SetState(StepStatus status, string text)
            {
                string glyph;
                switch (status)
                {
                    case StepStatus.Done: glyph = "✓ "; _result.ForeColor = _theme.Success; break;
                    case StepStatus.Warn: glyph = "! "; _result.ForeColor = _theme.Warning; break;
                    case StepStatus.Failed: glyph = "✕ "; _result.ForeColor = _theme.Error; break;
                    default: glyph = "• "; _result.ForeColor = _theme.Info; break;
                }
                _result.Text = glyph + text;
                _result.Visible = true;
            }
        }
    }
}
