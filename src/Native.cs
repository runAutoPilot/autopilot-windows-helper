using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace AutoPilot.Helper
{
    static class Native
    {
        public delegate bool EachWindow(IntPtr window, IntPtr extra);
        [StructLayout(LayoutKind.Sequential)] public struct Box { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct Input { public uint Type; public Union Data; }
        [StructLayout(LayoutKind.Explicit)] struct Union { [FieldOffset(0)] public Mouse Mouse; [FieldOffset(0)] public Key Key; }
        [StructLayout(LayoutKind.Sequential)] struct Mouse { public int X, Y; public uint Data, Flags, Time; public IntPtr Extra; }
        [StructLayout(LayoutKind.Sequential)] struct Key { public ushort Code, Scan; public uint Flags, Time; public IntPtr Extra; }

        [DllImport("user32.dll")] static extern bool EnumWindows(EachWindow each, IntPtr extra);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EachWindow each, IntPtr extra);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr window);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int how);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Box box);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window, int which);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder text, int size);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr window);
        [DllImport("user32.dll")] static extern bool AttachThreadInput(uint one, uint other, bool attach);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint which);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] inputs, int size);
        [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window, IntPtr target, uint flags);
        [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int which, out int value, int size);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint process);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder text, ref uint size);

        /// <summary>Visible windows, the front one first.</summary>
        public static List<IntPtr> Windows()
        {
            var found = new List<IntPtr>();
            EnumWindows((window, _) =>
            {
                bool hidden = DwmGetWindowAttribute(window, 14, out int cloaked, 4) == 0 && cloaked != 0;
                if (IsWindowVisible(window) && !hidden) found.Add(window);
                return true;
            }, IntPtr.Zero);
            return found;
        }

        public static Rectangle Bounds(IntPtr window) =>
            GetWindowRect(window, out Box box) ? Rectangle.FromLTRB(box.Left, box.Top, box.Right, box.Bottom) : Rectangle.Empty;

        public static bool HasCaption(IntPtr window) => (GetWindowLong(window, -16) & 0x00C00000) == 0x00C00000;

        public static string Title(IntPtr window)
        {
            var text = new StringBuilder(300);
            GetWindowText(window, text, text.Capacity);
            return text.ToString();
        }

        public static string Class(IntPtr window)
        {
            var text = new StringBuilder(260);
            GetClassName(window, text, text.Capacity);
            return text.ToString();
        }

        /// <summary>Store programs live inside a frame that belongs to Windows; this finds the program itself.</summary>
        public static uint ProcessOf(IntPtr window)
        {
            GetWindowThreadProcessId(window, out uint frame);
            if (Class(window) != "ApplicationFrameWindow") return frame;
            uint inside = frame;
            EnumChildWindows(window, (child, _) =>
            {
                GetWindowThreadProcessId(child, out uint process);
                if (process != frame) inside = process;
                return inside == frame;
            }, IntPtr.Zero);
            return inside;
        }

        public static string PathOf(uint process)
        {
            IntPtr handle = OpenProcess(0x1000, false, process);
            if (handle == IntPtr.Zero) return "";
            try
            {
                var text = new StringBuilder(1024);
                uint size = (uint)text.Capacity;
                return QueryFullProcessImageName(handle, 0, text, ref size) ? text.ToString() : "";
            }
            finally { CloseHandle(handle); }
        }

        /// <summary>A program started "as administrator" cannot be used by this helper, which is not.</summary>
        public static bool OutOfReach(uint process)
        {
            IntPtr handle = OpenProcess(0x1000, false, process);
            if (handle == IntPtr.Zero) return true;
            try
            {
                if (!OpenProcessToken(handle, 0x8, out IntPtr token)) return true;
                CloseHandle(token);
                return false;
            }
            finally { CloseHandle(handle); }
        }

        public static bool Locked()
        {
            IntPtr desktop = OpenInputDesktop(0, false, 0x0100);
            if (desktop == IntPtr.Zero) return true;
            CloseDesktop(desktop);
            return false;
        }

        public static void ToFront(IntPtr window)
        {
            if (IsIconic(window)) ShowWindow(window, 9);
            if (GetForegroundWindow() == window) return;
            uint front = GetWindowThreadProcessId(GetForegroundWindow(), out _), own = GetCurrentThreadId();
            bool joined = front != 0 && front != own && AttachThreadInput(own, front, true);
            BringWindowToTop(window);
            SetForegroundWindow(window);
            if (joined) AttachThreadInput(own, front, false);
        }

        public static IntPtr WindowAt(Point point) => GetAncestor(WindowFromPoint(point), 2);

        public static void Click(Point point)
        {
            SetCursorPos(point.X, point.Y);
            Send(new Input { Data = new Union { Mouse = new Mouse { Flags = 0x0002 } } }, new Input { Data = new Union { Mouse = new Mouse { Flags = 0x0004 } } });
        }

        public static void Press(ushort code) => Send(KeyInput(code, 0, 0), KeyInput(code, 0, 2));

        public static void SelectAll() => Send(KeyInput(0x11, 0, 0), KeyInput(0x41, 0, 0), KeyInput(0x41, 0, 2), KeyInput(0x11, 0, 2));

        public static void Type(string text)
        {
            // A line break would act as Enter, which can press the main button of a window.
            foreach (char letter in text.Replace("\r\n", " "))
            {
                char plain = char.IsControl(letter) ? ' ' : letter;
                Send(KeyInput(0, plain, 4), KeyInput(0, plain, 6));
            }
        }

        static Input KeyInput(ushort code, ushort scan, uint flags) =>
            new() { Type = 1, Data = new Union { Key = new Key { Code = code, Scan = scan, Flags = flags } } };

        static void Send(params Input[] inputs) => SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(Input)));
    }
}
