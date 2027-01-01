using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;

namespace AutoPilot.Helper
{
    /// <summary>A program the person can choose. Its path never leaves this computer.</summary>
    public sealed class ChosenProgram
    {
        public string Key { get; set; } = "";
        public string Name { get; set; } = "";
        public string Path { get; set; } = "";
    }

    static class Programs
    {
        /// <summary>What is open now and may be chosen.</summary>
        public static List<ChosenProgram> Open()
        {
            var found = new Dictionary<string, ChosenProgram>();
            foreach (IntPtr window in Native.Windows())
            {
                if (Native.Title(window).Length == 0 || Native.Bounds(window).Width < 50) continue;
                string path = Native.PathOf(Native.ProcessOf(window));
                if (!Rules.MayChoose(path) || found.ContainsKey(Rules.Key(path))) continue;
                found[Rules.Key(path)] = new ChosenProgram { Key = Id(path), Name = NameOf(path), Path = path };
            }
            return found.Values.OrderBy(program => program.Name).ToList();
        }

        /// <summary>A name for the server that says nothing about the folders here.</summary>
        static string Id(string path)
        {
            using var hash = System.Security.Cryptography.SHA256.Create();
            byte[] bytes = hash.ComputeHash(System.Text.Encoding.UTF8.GetBytes(Rules.Key(path)));
            return BitConverter.ToString(bytes, 0, 16).Replace("-", "").ToLowerInvariant();
        }

        static string NameOf(string path)
        {
            string name = "";
            try { name = FileVersionInfo.GetVersionInfo(path).FileDescription ?? ""; }
            catch (Exception cause) when (cause is IOException or UnauthorizedAccessException) { }
            name = name.Trim().Length > 0 ? name.Trim() : System.IO.Path.GetFileNameWithoutExtension(path);
            return name.Length > 80 ? name.Substring(0, 80) : name;
        }

        /// <summary>The window to use, and the menus and lists that are open above it.</summary>
        public static (IntPtr Main, List<IntPtr> Above) WindowsOf(ChosenProgram program)
        {
            string key = Rules.Key(program.Path);
            List<IntPtr> own = Native.Windows().Where(window =>
                Rules.Key(Native.PathOf(Native.ProcessOf(window))) == key && Native.Bounds(window) is { Width: > 1, Height: > 1 }).ToList();
            IntPtr main = own.FirstOrDefault(window => Native.IsWindowEnabled(window) && Native.HasCaption(window));
            if (main == IntPtr.Zero)
            {
                main = own.Where(window => Native.IsWindowEnabled(window) && Native.Class(window) != "#32768")
                    .OrderByDescending(window => { Rectangle box = Native.Bounds(window); return box.Width * box.Height; }).FirstOrDefault();
            }
            return (main, main == IntPtr.Zero ? new List<IntPtr>() : own.TakeWhile(window => window != main).Where(window => !Native.HasCaption(window)).ToList());
        }
    }
}
