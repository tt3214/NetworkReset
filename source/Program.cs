using System;
using NetworkReset.UI;
using WUH.Shared;

namespace NetworkReset
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args) => UtilityForm.RunApp("Network Reset", () => new MainForm(args));
    }
}
