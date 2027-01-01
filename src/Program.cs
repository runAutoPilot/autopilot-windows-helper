using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace AutoPilot.Helper
{
    static class Program
    {
        /// <summary>The one place that holds AutoPilot's address.</summary>
        const string Server = "https://autopilot-portable-api.onrender.com";

        [STAThread]
        static void Main(string[] given)
        {
            string folder = Value(given, "--folder") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AutoPilot Helper");
            using var only = new Mutex(true, @"Local\AutoPilotHelper" + (uint)folder.GetHashCode(), out bool first);
            if (!first)
            {
                MessageBox.Show("AutoPilot Helper is already open. Look for it next to the clock.", "AutoPilot Helper");
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(Settings.Load(folder), new Link(Value(given, "--server") ?? Server), given.Contains("--quiet")));
        }

        static string? Value(IReadOnlyList<string> given, string name) =>
            Enumerable.Range(0, Math.Max(0, given.Count - 1)).Where(at => given[at] == name).Select(at => given[at + 1]).FirstOrDefault();
    }
}
