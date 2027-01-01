using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace AutoPilot.Helper
{
    /// <summary>
    /// Sees and uses one chosen program through the names of its buttons and fields, as a screen reader does.
    /// It never reads a password and never touches another program.
    /// </summary>
    public sealed class ProgramWindow
    {
        sealed class Control
        {
            public AutomationElement Element = null!;
            public Rectangle Box;
            public string Kind = "", Name = "", Type = "";
            public string? Value;
            public List<string>? Options;
        }

        sealed class Words
        {
            public Rectangle Box;
            public string Path = "", Text = "";
            public bool Heading;
            public int Column;
            public List<Words> Row = new();
        }

        const int Width = 1280, Height = 900, MostControls = 300;
        readonly ChosenProgram program;
        readonly bool mayFill;
        readonly List<Control> controls = new();
        readonly List<List<Words>> rows = new();
        readonly List<Rectangle> secrets = new();
        IntPtr main;
        List<IntPtr> above = new();

        ProgramWindow(ChosenProgram program, bool mayFill)
        {
            this.program = program;
            this.mayFill = mayFill;
        }

        /// <summary>Brings the program to the front, and starts it when it is closed.</summary>
        public static ProgramWindow Open(ChosenProgram program, bool mayFill)
        {
            var window = new ProgramWindow(program, mayFill);
            if (Native.Locked()) throw new Problem("COMPUTER_LOCKED");
            if (Programs.WindowsOf(program).Main == IntPtr.Zero)
            {
                try { Process.Start(new ProcessStartInfo(program.Path) { UseShellExecute = true })?.Dispose(); }
                catch (Exception cause) when (cause is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { throw new Problem("PROGRAM_CLOSED"); }
                var waited = Stopwatch.StartNew();
                while (Programs.WindowsOf(program).Main == IntPtr.Zero)
                {
                    if (waited.Elapsed.TotalSeconds > 20) throw new Problem("PROGRAM_CLOSED");
                    Thread.Sleep(250);
                }
                Settle();
            }
            window.Find();
            if (Native.OutOfReach(Native.ProcessOf(window.main))) throw new Problem("PROGRAM_PROTECTED");
            Native.ToFront(window.main);
            return window;
        }

        void Find()
        {
            if (Native.Locked()) throw new Problem("COMPUTER_LOCKED");
            (main, above) = Programs.WindowsOf(program);
            if (main == IntPtr.Zero) throw new Problem("PROGRAM_CLOSED");
            if (Native.IsIconic(main)) { Native.ToFront(main); Settle(); }
        }

        static void Settle() => Thread.Sleep(350);

        public object View()
        {
            Read();
            return new Dictionary<string, object?>
            {
                ["title"] = Clean(Native.Title(main).TrimStart('*'), 200),
                ["text"] = Shorten(string.Join("\n", rows.Select(row => string.Join(" | ", row.Select(words => words.Text)))), 14000),
                ["controls"] = controls.Select((control, at) =>
                {
                    var entry = new Dictionary<string, object?>
                    {
                        ["kind"] = control.Kind, ["name"] = control.Name, ["ref"] = at + 1, ["type"] = control.Type, ["value"] = control.Value,
                    };
                    if (control.Options != null) entry["options"] = control.Options;
                    return entry;
                }).ToList(),
            };
        }

        void Read()
        {
            Find();
            controls.Clear();
            rows.Clear();
            secrets.Clear();
            var words = new List<Words>();
            var request = new CacheRequest { TreeScope = TreeScope.Subtree, TreeFilter = Automation.ControlViewCondition };
            foreach (AutomationProperty property in new[]
            {
                AutomationElement.NameProperty, AutomationElement.ControlTypeProperty, AutomationElement.BoundingRectangleProperty,
                AutomationElement.IsEnabledProperty, AutomationElement.IsOffscreenProperty, AutomationElement.IsPasswordProperty,
                AutomationElement.AutomationIdProperty, AutomationElement.ClassNameProperty,
                AutomationElement.IsValuePatternAvailableProperty, AutomationElement.IsInvokePatternAvailableProperty,
                ValuePattern.ValueProperty, ValuePattern.IsReadOnlyProperty, TogglePattern.ToggleStateProperty, SelectionItemPattern.IsSelectedProperty,
            }) request.Add(property);
            // A list that opened lies above the window, so it is used first.
            foreach (IntPtr window in above.Concat(new[] { main }))
            {
                AutomationElement root;
                try { root = AutomationElement.FromHandle(window).GetUpdatedCache(request); }
                catch (ElementNotAvailableException) { continue; }
                Collect(root, words, new Dictionary<string, int>(), false);
            }
            foreach (Words entry in words.OrderBy(entry => entry.Box.Top + entry.Box.Height / 2))
            {
                int middle = entry.Box.Top + entry.Box.Height / 2;
                List<Words>? last = rows.LastOrDefault();
                if (last != null && Math.Abs(last[0].Box.Top + last[0].Box.Height / 2 - middle) <= Math.Min(last[0].Box.Height, entry.Box.Height) / 2) last.Add(entry);
                else rows.Add(new List<Words> { entry });
            }
            foreach (List<Words> row in rows)
            {
                row.Sort((one, other) => one.Box.Left.CompareTo(other.Box.Left));
                for (int at = 0; at < row.Count; at++) { row[at].Column = at; row[at].Row = row; }
            }
        }

        void Collect(AutomationElement element, List<Words> words, Dictionary<string, int> same, bool inTable)
        {
            AutomationElement.AutomationElementInformation seen = element.Cached;
            ControlType type = seen.ControlType;
            if (type == ControlType.TitleBar || type == ControlType.ScrollBar) return;
            Rectangle box = Whole(seen.BoundingRectangle);
            bool visible = !seen.IsOffscreen && box.Width > 0 && box.Height > 0;
            if (seen.IsPassword)
            {
                if (visible) secrets.Add(box);
                return;
            }
            string name = Clean(seen.Name, 100);
            bool hasValue = (bool)element.GetCachedPropertyValue(AutomationElement.IsValuePatternAvailableProperty);
            string? value = hasValue ? element.GetCachedPropertyValue(ValuePattern.ValueProperty) as string ?? "" : null;
            bool fixedValue = !hasValue || (bool)element.GetCachedPropertyValue(ValuePattern.IsReadOnlyProperty);
            if (visible && seen.IsEnabled && controls.Count < MostControls && Usable(element, type, name, value, fixedValue) is Control control)
            {
                control.Element = element;
                control.Box = box;
                controls.Add(control);
            }
            AutomationElementCollection children = element.CachedChildren;
            bool table = inTable || type == ControlType.DataGrid || type == ControlType.Table;
            bool button = type == ControlType.Button || type == ControlType.MenuItem || type == ControlType.SplitButton || type == ControlType.TabItem;
            string text = Clean(hasValue && (table || type == ControlType.Edit || type == ControlType.Document || type == ControlType.ComboBox) ? value : seen.Name, 500);
            bool leaf = children.Count == 0 || type == ControlType.Edit || type == ControlType.ComboBox || type == ControlType.Document;
            if (visible && !button && leaf && text.Length > 0 && type != ControlType.Image && type != ControlType.Window && type != ControlType.Pane)
            {
                string id = Regex.IsMatch(seen.AutomationId ?? "", @"^\d*$") ? "" : seen.AutomationId!;
                string path = Clean($"{type.ProgrammaticName}|{id}|{seen.ClassName}", 400);
                same[path] = same.TryGetValue(path, out int count) ? count + 1 : 0;
                words.Add(new Words { Box = box, Path = $"{path}|{same[path]}", Text = text, Heading = type == ControlType.Header || type == ControlType.HeaderItem });
            }
            if (type == ControlType.ComboBox) return;
            foreach (AutomationElement child in children) Collect(child, words, same, table);
        }

        static Control? Usable(AutomationElement element, ControlType type, string name, string? value, bool fixedValue)
        {
            if (type == ControlType.ComboBox)
            {
                List<string> options = element.CachedChildren.Cast<AutomationElement>()
                    .SelectMany(child => new[] { child }.Concat(child.CachedChildren.Cast<AutomationElement>()))
                    .Where(child => child.Cached.ControlType == ControlType.ListItem).Select(child => Clean(child.Cached.Name, 80))
                    .Where(option => option.Length > 0).Distinct().Take(40).ToList();
                return options.Count > 0
                    ? new Control { Kind = "choice", Name = name, Type = "select", Value = Clean(value, 100), Options = options }
                    : new Control { Kind = "field", Name = name, Type = "combo", Value = Clean(value, 200) };
            }
            if (type == ControlType.Edit || type == ControlType.Document || type == ControlType.Spinner)
            {
                // A text without the usual way in can still be typed into.
                return value != null && fixedValue ? null : new Control { Kind = "field", Name = name, Type = "field", Value = Clean(value, 200) };
            }
            if (type == ControlType.CheckBox)
            {
                object state = element.GetCachedPropertyValue(TogglePattern.ToggleStateProperty);
                return new Control { Kind = "choice", Name = name, Type = "checkbox", Value = state is ToggleState.On ? "yes" : "no" };
            }
            if (type == ControlType.RadioButton)
            {
                object state = element.GetCachedPropertyValue(SelectionItemPattern.IsSelectedProperty);
                return new Control { Kind = "choice", Name = name, Type = "radio", Value = state is true ? "yes" : "no" };
            }
            bool press = type == ControlType.Button || type == ControlType.SplitButton || type == ControlType.MenuItem || type == ControlType.TabItem ||
                type == ControlType.TreeItem || type == ControlType.ListItem || type == ControlType.DataItem || type == ControlType.Hyperlink ||
                (bool)element.GetCachedPropertyValue(AutomationElement.IsInvokePatternAvailableProperty);
            if (!press) return null;
            if (name.Length == 0 && (type == ControlType.ListItem || type == ControlType.DataItem))
                name = Clean(string.Join(", ", element.CachedChildren.Cast<AutomationElement>().Select(child => child.Cached.Name).Where(part => part.Length > 0)), 100);
            return name.Length == 0 ? null : new Control { Kind = "button", Name = name, Type = type.ProgrammaticName.Replace("ControlType.", "").ToLowerInvariant() };
        }

        /// <summary>The control the server means, and only while it is still the same one.</summary>
        Control Given(IDictionary<string, object?> order)
        {
            int at = Convert.ToInt32(order["ref"]) - 1;
            Control? control = at >= 0 && at < controls.Count ? controls[at] : null;
            if (control == null || control.Name != order["name"] as string || control.Type != order["type"] as string) throw new InvalidOperationException("The window has changed");
            Find();
            AutomationElement.AutomationElementInformation now = control.Element.Current;
            if (!now.IsEnabled || now.IsPassword || (now.Name.Length > 0 && !control.Name.StartsWith(Clean(now.Name, 100), StringComparison.Ordinal)))
                throw new InvalidOperationException("The window has changed");
            return control;
        }

        static readonly object Held = new Dictionary<string, object> { ["held"] = true };
        static readonly object Done = new Dictionary<string, object> { ["held"] = false };

        public object Press(IDictionary<string, object?> order)
        {
            Control control = Given(order);
            if (control.Kind != "button") throw new InvalidOperationException("Not a button");
            if (!(order["approved"] is true) && Rules.NeedsPerson(control.Name, control.Type)) return Held;
            if (Get<ExpandCollapsePattern>(control, ExpandCollapsePattern.Pattern) is { } branch && branch.Current.ExpandCollapseState != ExpandCollapseState.LeafNode && control.Type is "menuitem" or "splitbutton")
                InTime(() => Get<ExpandCollapsePattern>(control, ExpandCollapsePattern.Pattern)!.Expand());
            else if (Get<InvokePattern>(control, InvokePattern.Pattern) is { } button && control.Type is not ("listitem" or "dataitem" or "treeitem"))
                InTime(button.Invoke);
            else if (Get<SelectionItemPattern>(control, SelectionItemPattern.Pattern) is { } item)
            {
                InTime(item.Select);
                if (control.Type == "treeitem" && Get<ExpandCollapsePattern>(control, ExpandCollapsePattern.Pattern) is { Current.ExpandCollapseState: ExpandCollapseState.Collapsed } tree) InTime(tree.Expand);
            }
            else Click(control);
            Settle();
            return Done;
        }

        /// <summary>Opening a dialog can keep a press "busy" until the dialog closes, so nobody waits for it.</summary>
        static void InTime(Action action)
        {
            Task work = Task.Run(action);
            try { work.Wait(2500); }
            catch (AggregateException cause) { throw cause.InnerException ?? cause; }
            work.ContinueWith(task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
        }

        static T? Get<T>(Control control, AutomationPattern pattern) where T : class =>
            control.Element.TryGetCurrentPattern(pattern, out object found) ? found as T : null;

        void Click(Control control)
        {
            Native.ToFront(main);
            Rectangle box = Whole(control.Element.Current.BoundingRectangle);
            var middle = new Point(box.Left + box.Width / 2, box.Top + box.Height / 2);
            IntPtr there = Native.WindowAt(middle);
            if (box.IsEmpty || (there != main && !above.Contains(there))) throw new InvalidOperationException("Something else lies above it");
            Native.Click(middle);
        }

        void Focus(Control control)
        {
            Native.ToFront(main);
            control.Element.SetFocus();
            Thread.Sleep(80);
            if (!control.Element.Current.HasKeyboardFocus || !IsOwn(Native.GetForegroundWindow())) throw new InvalidOperationException("The field did not take the keyboard");
        }

        bool IsOwn(IntPtr window) => window != IntPtr.Zero && Rules.Key(Native.PathOf(Native.ProcessOf(window))) == Rules.Key(program.Path);

        public object Fill(IDictionary<string, object?> order)
        {
            Control control = Given(order);
            string value = order["value"] as string ?? "";
            if (control.Kind == "button") throw new InvalidOperationException("Not a field");
            if (!mayFill && !Rules.IsSearchField(control.Name)) return Held;
            if (control.Type == "checkbox")
            {
                var box = Get<TogglePattern>(control, TogglePattern.Pattern) ?? throw new InvalidOperationException("Cannot be ticked");
                ToggleState wanted = Yes(value) ? ToggleState.On : ToggleState.Off;
                // Some boxes have three states. Each click is given time to show before another one.
                for (int tries = 0; tries < 2 && box.Current.ToggleState != wanted; tries++)
                {
                    ToggleState before = box.Current.ToggleState;
                    box.Toggle();
                    for (int waits = 0; waits < 20 && box.Current.ToggleState == before; waits++) Thread.Sleep(50);
                    if (box.Current.ToggleState == before) break;
                }
                if (box.Current.ToggleState != wanted) throw new InvalidOperationException("It did not change");
            }
            else if (control.Type == "radio")
            {
                if (Yes(value)) (Get<SelectionItemPattern>(control, SelectionItemPattern.Pattern) ?? throw new InvalidOperationException("Cannot be chosen")).Select();
            }
            else if (control.Type == "select") Choose(control, value);
            else if (Get<ValuePattern>(control, ValuePattern.Pattern) is { Current.IsReadOnly: false } field) field.SetValue(value);
            else
            {
                Focus(control);
                Native.SelectAll();
                Native.Type(value);
            }
            Settle();
            return Done;
        }

        static void Choose(Control control, string value)
        {
            var list = Get<ExpandCollapsePattern>(control, ExpandCollapsePattern.Pattern);
            list?.Expand();
            Thread.Sleep(200);
            try
            {
                AutomationElement? option = control.Element.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem))
                    .Cast<AutomationElement>().FirstOrDefault(entry => Clean(entry.Current.Name, 80) == value);
                if (option == null || !option.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object item)) throw new InvalidOperationException("No such choice");
                ((SelectionItemPattern)item).Select();
            }
            finally { list?.Collapse(); }
        }

        /// <summary>Enter presses the main button of many windows, such as Save, whatever field it is typed in. So it is never free.</summary>
        public object Enter(IDictionary<string, object?> order)
        {
            Given(order);
            return Held;
        }

        public object Scroll(bool down)
        {
            Find();
            var request = new PropertyCondition(AutomationElement.IsScrollPatternAvailableProperty, true);
            AutomationElement? largest = AutomationElement.FromHandle(main).FindAll(TreeScope.Subtree, request).Cast<AutomationElement>()
                .Where(entry => ((ScrollPattern)entry.GetCurrentPattern(ScrollPattern.Pattern)).Current.VerticallyScrollable)
                .OrderByDescending(entry => entry.Current.BoundingRectangle.Width * entry.Current.BoundingRectangle.Height).FirstOrDefault();
            if (largest != null)
                ((ScrollPattern)largest.GetCurrentPattern(ScrollPattern.Pattern)).ScrollVertical(down ? ScrollAmount.LargeIncrement : ScrollAmount.LargeDecrement);
            Settle();
            return Done;
        }

        float Scale(Rectangle box) => Math.Min(1f, Math.Min(Width / (float)box.Width, Height / (float)box.Height));

        /// <summary>What lies at a point of the picture.</summary>
        public object At(int x, int y)
        {
            Rectangle box = Native.Bounds(main);
            float scale = Scale(box);
            var point = new Point(box.Left + (int)(x / scale), box.Top + (int)(y / scale));
            int reference = Enumerable.Range(0, controls.Count).Where(at => controls[at].Box.Contains(point))
                .OrderBy(at => controls[at].Box.Width * controls[at].Box.Height).Select(at => at + 1).FirstOrDefault();
            Words? taken = rows.SelectMany(row => row).Where(words => Away(words.Box, point) <= 30)
                .OrderBy(words => Away(words.Box, point)).ThenBy(words => words.Box.Width * words.Box.Height).FirstOrDefault();
            return new Dictionary<string, object?>
            {
                ["password"] = secrets.Any(secret => secret.Contains(point)),
                ["ref"] = reference == 0 ? null : reference,
                ["figure"] = taken == null || taken.Text.Length > 120 ? null : new Dictionary<string, object?>
                {
                    ["beside"] = Beside(taken), ["column"] = taken.Column, ["path"] = taken.Path, ["value"] = taken.Text,
                    ["heading"] = Shorten(rows.SelectMany(row => row).FirstOrDefault(words => words.Heading && words != taken
                        && words.Box.Left < taken.Box.Right && words.Box.Right > taken.Box.Left)?.Text ?? "", 60),
                },
            };
        }

        static double Away(Rectangle box, Point point)
        {
            double x = Math.Max(Math.Max(box.Left - point.X, 0), point.X - box.Right), y = Math.Max(Math.Max(box.Top - point.Y, 0), point.Y - box.Bottom);
            return Math.Sqrt(x * x + y * y);
        }

        /// <summary>The name of a figure: the first text of its row, or else the text just above it.</summary>
        string Beside(Words taken)
        {
            Words? first = taken.Row.FirstOrDefault(words => words != taken) ?? rows.SelectMany(row => row)
                .Where(words => words.Box.Bottom <= taken.Box.Top + 2 && taken.Box.Top - words.Box.Bottom < 60 && words.Box.Left < taken.Box.Right && words.Box.Right > taken.Box.Left)
                .OrderByDescending(words => words.Box.Bottom).FirstOrDefault();
            return Shorten(first?.Text ?? "", 120);
        }

        /// <summary>Finds the figure again by its place and by the name beside it, so a row that moved does not bring the wrong one.</summary>
        public object? Figure(IDictionary<string, object?> place)
        {
            Read();
            string beside = place["beside"] as string ?? "", path = place["path"] as string ?? "";
            int column = Convert.ToInt32(place["column"]);
            List<Words> all = rows.SelectMany(row => row).Where(words => words.Text.Length <= 120).ToList();
            Words? there = all.FirstOrDefault(words => words.Path == path);
            if (there != null && Beside(there) == beside) return Found(there, null);
            List<Words> moved = beside.Length == 0 ? new List<Words>() : all.Where(words => words.Column == column && Beside(words) == beside).ToList();
            if (moved.Count == 1) return Found(moved[0], null);
            return there == null ? null : Found(there, Beside(there));
        }

        static object Found(Words words, string? now) => new Dictionary<string, object?> { ["now"] = now, ["value"] = words.Text };

        /// <summary>A picture of this program's own windows, also when another window covers them.</summary>
        public string Picture()
        {
            Find();
            Rectangle box = Native.Bounds(main);
            float scale = Scale(box);
            using var page = new Bitmap(Width, Height, PixelFormat.Format24bppRgb);
            using (Graphics canvas = Graphics.FromImage(page))
            {
                canvas.Clear(Color.White);
                canvas.InterpolationMode = InterpolationMode.HighQualityBicubic;
                foreach (IntPtr window in new[] { main }.Concat(Enumerable.Reverse(above)))
                {
                    Rectangle part = Native.Bounds(window);
                    if (part.Width < 1 || part.Height < 1) continue;
                    using var shot = new Bitmap(part.Width, part.Height, PixelFormat.Format32bppRgb);
                    Print(window, shot, 2);
                    // Some older programs draw themselves only when asked in the older way.
                    if (Blank(shot)) Print(window, shot, 0);
                    canvas.DrawImage(shot, (part.Left - box.Left) * scale, (part.Top - box.Top) * scale, part.Width * scale, part.Height * scale);
                }
            }
            ImageCodecInfo jpeg = ImageCodecInfo.GetImageEncoders().First(codec => codec.FormatID == ImageFormat.Jpeg.Guid);
            using var quality = new EncoderParameters(1);
            quality.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 70L);
            using var file = new MemoryStream();
            page.Save(file, jpeg, quality);
            return Convert.ToBase64String(file.ToArray());
        }

        static void Print(IntPtr window, Bitmap shot, uint how)
        {
            using Graphics own = Graphics.FromImage(shot);
            IntPtr target = own.GetHdc();
            try { Native.PrintWindow(window, target, how); }
            finally { own.ReleaseHdc(target); }
        }

        static bool Blank(Bitmap shot)
        {
            int first = shot.GetPixel(shot.Width / 2, shot.Height / 2).ToArgb();
            for (int x = 1; x < 30; x++)
                for (int y = 1; y < 30; y++)
                    if (shot.GetPixel(x * (shot.Width - 1) / 30, y * (shot.Height - 1) / 30).ToArgb() != first) return false;
            return true;
        }

        static bool Yes(string value) => Regex.IsMatch(value, "^(?:yes|true|on|1)$", RegexOptions.IgnoreCase);

        static Rectangle Whole(System.Windows.Rect box) =>
            box.IsEmpty || double.IsInfinity(box.Width) ? Rectangle.Empty : new Rectangle((int)box.X, (int)box.Y, (int)box.Width, (int)box.Height);

        static string Shorten(string text, int limit) => text.Length > limit ? text.Substring(0, limit) : text;

        static string Clean(string? text, int limit) => Shorten(Regex.Replace(text ?? "", @"\s+", " ").Trim(), limit);
    }
}
