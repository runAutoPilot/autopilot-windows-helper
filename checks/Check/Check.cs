using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Automation;
using System.Windows.Forms;
using AutoPilot.Helper;
using Map = System.Collections.Generic.Dictionary<string, object>;

// Uses the real helper on a real Windows screen, with a pretend server.
static class Check
{
    static readonly JavaScriptSerializer Json = new() { MaxJsonLength = int.MaxValue };
    static readonly object Gate = new();
    static Map? order, answer;
    static long number = 1000;
    static List<Map> programs = new();
    static int wrong;
    static string pictures = "";

    static void That(bool right, string what)
    {
        Console.WriteLine((right ? "ok    " : "WRONG ") + what);
        if (!right) wrong++;
    }

    static int Main(string[] given)
    {
        string root = given[0];
        pictures = Path.Combine(root, "pictures");
        Directory.CreateDirectory(pictures);
        Judge();
        var opened = new List<Process>();
        string folder = Path.Combine(Path.GetTempPath(), "helper-check-" + Guid.NewGuid().ToString("N"));
        try
        {
            var server = new HttpListener();
            server.Prefixes.Add("http://localhost:58231/");
            server.Start();
            new Thread(() => { while (server.IsListening) { HttpListenerContext call = server.GetContext(); ThreadPool.QueueUserWorkItem(_ => Serve(call)); } }) { IsBackground = true }.Start();
            opened.Add(Process.Start(Path.Combine(root, "Sample.exe")));
            File.WriteAllText(Path.Combine(root, "private note.txt"), "nobody may read this");
            opened.Add(Process.Start("notepad.exe", "\"" + Path.Combine(root, "private note.txt") + "\""));
            Thread.Sleep(4000);
            opened.Add(Process.Start(Path.Combine(root, "AutoPilotHelper.exe"), $"--server http://localhost:58231 --folder \"{folder}\""));
            Use(folder);
        }
        catch (Exception cause) { That(false, "the check itself: " + cause); Screen("failed"); }
        finally { foreach (Process process in opened) try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) { } }
        Console.WriteLine(wrong == 0 ? "ALL RIGHT" : wrong + " WRONG");
        return wrong == 0 ? 0 : 1;
    }

    static void Judge()
    {
        Rules.English = true;
        foreach (string name in new[] { "&Save", "Save and close", "Post", "Delete", "OK", "Yes", "Submit", "Pay bills", "", "Frobnicate", "إرسال", "Speichern", "Write off", "Log out" })
            That(Rules.NeedsPerson(name, "button"), $"asks before \"{name}\"");
        foreach (string name in new[] { "Customers", "Search", "Next", "Profit & Loss", "Five", "Refresh", "Balance sheet" })
            That(!Rules.NeedsPerson(name, "button"), $"free: \"{name}\"");
        That(!Rules.NeedsPerson("Payment to Rose", "dataitem"), "choosing a row is free");
        That(!Rules.NeedsPerson("&Customer list", "menuitem"), "opening a menu entry is free");
        That(Rules.NeedsPerson("&Delete all customers", "menuitem"), "asks before a risky menu entry");
        That(Rules.NeedsPerson("حذف", "menuitem"), "asks before a menu entry in another script");
        Rules.English = false;
        That(Rules.NeedsPerson("Löschen", "menuitem"), "asks before every unknown menu entry on a Windows in another language");
        Rules.English = true;
        foreach (string path in new[] { @"C:\Program Files\Google\Chrome\Application\chrome.exe", @"C:\Windows\System32\cmd.exe", @"C:\Windows\explorer.exe", @"C:\Windows\System32\anything.exe", @"C:\x\KeePass.exe", "" })
            That(!Rules.MayChoose(path), $"cannot be chosen: {path}");
        That(Rules.MayChoose(@"C:\Program Files\Intuit\QuickBooks\qbw.exe"), "an accounting program can be chosen");
        That(Rules.Key(@"C:\Program Files\WindowsApps\A.B_1.2_x64__q\A.exe") == Rules.Key(@"C:\Program Files\WindowsApps\A.B_1.3_x64__q\A.exe"), "a Store program stays chosen after an update");
    }

    static void Serve(HttpListenerContext call)
    {
        try
        {
            string path = call.Request.Url.AbsolutePath, body = new StreamReader(call.Request.InputStream, Encoding.UTF8).ReadToEnd();
            var sent = Json.Deserialize<Map>(body);
            object? data = null;
            if (path.EndsWith("/connect"))
            {
                if ((string)sent["code"] != "ABCD-2345") { Reply(call, 400, new Map { ["error"] = new Map { ["message"] = "This code is not right or too old." } }); return; }
                data = new Map { ["token"] = new string('t', 43), ["company"] = "Check Company" };
            }
            else if (call.Request.Headers["Authorization"] != "Bearer " + new string('t', 43)) { Reply(call, 401, new Map()); return; }
            else if (path.EndsWith("/programs")) lock (Gate) programs = ((System.Collections.ArrayList)sent["programs"]).Cast<Map>().ToList();
            else if (path.EndsWith("/next"))
            {
                lock (Gate)
                {
                    if (sent.TryGetValue("answer", out object back)) { answer = (Map)back; order = null; Monitor.PulseAll(Gate); }
                    for (var waited = Stopwatch.StartNew(); order == null && waited.ElapsedMilliseconds < 2000;) Monitor.Wait(Gate, 200);
                    data = order;
                }
            }
            Reply(call, 200, new Map { ["data"] = data! });
        }
        catch (Exception cause) { Console.WriteLine("server: " + cause.Message); }
    }

    static void Reply(HttpListenerContext call, int status, object body)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(Json.Serialize(body));
        call.Response.StatusCode = status;
        call.Response.OutputStream.Write(bytes, 0, bytes.Length);
        call.Response.Close();
    }

    static Map Ask(Map what, long? again = null)
    {
        lock (Gate)
        {
            answer = null;
            order = new Map { ["id"] = again ?? ++number, ["order"] = what };
            Monitor.PulseAll(Gate);
            for (var waited = Stopwatch.StartNew(); answer == null;)
            {
                if (waited.Elapsed.TotalSeconds > 45) throw new TimeoutException("no answer to " + what["do"]);
                Monitor.Wait(Gate, 500);
            }
            return answer;
        }
    }

    static Map Value(Map what)
    {
        Map got = Ask(what);
        return got.TryGetValue("value", out object value) && value is Map map ? map : throw new InvalidOperationException($"{what["do"]}: {Json.Serialize(got)}");
    }

    static Map View() => Value(new Map { ["do"] = "view" });
    static List<Map> Controls(Map view) => ((System.Collections.ArrayList)view["controls"]).Cast<Map>().ToList();
    static Map Named(Map view, string name) => Controls(view).FirstOrDefault(control => ((string)control["name"]).Replace("&", "") == name)
        ?? throw new InvalidOperationException($"no \"{name}\" in {Json.Serialize(view)}");
    static Map To(string what, Map control, params (string, object)[] more)
    {
        var made = new Map { ["do"] = what, ["kind"] = control["kind"], ["name"] = control["name"], ["ref"] = control["ref"], ["type"] = control["type"] };
        foreach ((string key, object value) in more) made[key] = value;
        return made;
    }
    static bool Held(Map given) => given["held"] is true;

    static AutomationElement Find(string window, string id)
    {
        for (var waited = Stopwatch.StartNew(); ;)
        {
            AutomationElement? top = AutomationElement.RootElement.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.NameProperty, window));
            AutomationElement? part = top?.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));
            if (part != null) return part;
            if (waited.Elapsed.TotalSeconds > 15) throw new InvalidOperationException($"{id} did not appear in {window}");
            Thread.Sleep(200);
        }
    }

    static void Until(Func<bool> done, string what)
    {
        var waited = Stopwatch.StartNew();
        while (!done() && waited.Elapsed.TotalSeconds < 15) Thread.Sleep(200);
        That(done(), what);
    }

    static void Screen(string name)
    {
        Rectangle all = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
        using var shot = new Bitmap(all.Width, all.Height);
        using (Graphics canvas = Graphics.FromImage(shot)) canvas.CopyFromScreen(Point.Empty, Point.Empty, all.Size);
        shot.Save(Path.Combine(pictures, name + ".png"));
    }

    static void Keep(string name)
    {
        string jpeg = (string)Ask(new Map { ["do"] = "picture" })["value"];
        File.WriteAllBytes(Path.Combine(pictures, name + ".jpg"), Convert.FromBase64String(jpeg));
        That(jpeg.StartsWith("/9j/") && jpeg.Length < 1_300_000, $"a picture of the window ({jpeg.Length / 1024} KB)");
    }

    static void Use(string folder)
    {
        const string helper = "AutoPilot Helper";
        void Connect(string code)
        {
            ((ValuePattern)Find(helper, "code").GetCurrentPattern(ValuePattern.Pattern)).SetValue(code);
            ((InvokePattern)Find(helper, "connect").GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        }
        Connect("WRONGCODE");
        Thread.Sleep(1500);
        Screen("1-connect");
        Connect("ABCD-2345");
        AutomationElement list = Find(helper, "programs");
        List<AutomationElement> Items() => list.FindAll(TreeScope.Children, Condition.TrueCondition).Cast<AutomationElement>().ToList();
        Until(() => Items().Any(item => item.Current.Name == "Sample Ledger"), "the open ledger is offered");
        Console.WriteLine("offered: " + string.Join(", ", Items().Select(item => item.Current.Name)));
        ((TogglePattern)Items().First(item => item.Current.Name == "Sample Ledger").GetCurrentPattern(TogglePattern.Pattern)).Toggle();
        Until(() => { lock (Gate) return programs.Count == 1; }, "the server learns the chosen program");
        string key = (string)programs[0]["key"];
        That(Json.Serialize(programs).IndexOf(":\\", StringComparison.Ordinal) < 0 && !Json.Serialize(programs).Contains("Sample.exe"), "but not where it is on the disk");
        That(!File.ReadAllText(Path.Combine(folder, "settings.json")).Contains("tttttt"), "the key is stored encrypted");
        Screen("2-programs");

        That((string)Ask(new Map { ["do"] = "open", ["program"] = "other", ["may_fill"] = true })["error"] == "PROGRAM_NOT_CHOSEN", "a program nobody chose is refused");
        That((string)Ask(new Map { ["do"] = "view" })["error"] == "PROGRAM_CLOSED", "and nothing can be seen then");
        That(!Ask(new Map { ["do"] = "open", ["program"] = key, ["may_fill"] = true }).ContainsKey("error"), "the chosen program opens");
        Map view = View();
        string text = (string)view["text"];
        Console.WriteLine(text + "\n" + string.Join("; ", Controls(view).Select(control => control["type"] + ":" + control["name"] + "=" + control["value"])));
        That((string)view["title"] == "Sample Ledger", "the window's name");
        That(text.Contains("Rose Ltd | USD 41.00"), "a row of the table is read as one line");
        That(!Json.Serialize(view).Contains("hidden") && !Json.Serialize(view).Contains("Password"), "the password field is not reported");
        That(!Json.Serialize(view).Contains("nobody may read"), "the private note is not seen");
        Keep("3-ledger");
        Screen("4-working");

        Ask(To("fill", Named(view, "Amount"), ("value", "12.50")));
        Map kind = Named(view, "Kind");
        That((string)kind["type"] == "select", "the choices of a list are read");
        That(!Held(Value(To("fill", kind, ("value", "Credit note")))), "a choice is made");
        That(!Held(Value(To("fill", Named(view, "Paid"), ("value", "yes")))), "a box is ticked");
        That(Held(Value(To("press", Named(view, "Save"), ("approved", false)))), "Save waits for a person");
        That(((string)View()["text"]).Contains("Saved 0 times"), "and nothing was saved");
        view = View();
        Map save = To("press", Named(view, "Save"), ("approved", true));
        That(!Held(Value(save)), "Save is pressed after the yes");
        Ask(save, number);
        That(((string)View()["text"]).Contains("Saved 1 times: 12.50 Credit note paid"), "once, even when the order comes twice, with what was filled in");
        That(Held(Value(To("enter", Named(View(), "Amount")))), "Enter in a normal field waits for a person");
        That(Held(Value(To("enter", Named(View(), "Search customers")))), "and in a search field, because it would press Save");
        That(((string)View()["text"]).Contains("Saved 1 times"), "so nothing was saved again");

        view = View();
        AutomationElement sample = AutomationElement.RootElement.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.NameProperty, "Sample Ledger"));
        System.Windows.Rect all = sample.Current.BoundingRectangle;
        AutomationElement cell = sample.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>()
            .First(part => part.TryGetCurrentPattern(ValuePattern.Pattern, out object value) && ((ValuePattern)value).Current.Value == "USD 1,250.00");
        double scale = Math.Min(1, Math.Min(1280 / all.Width, 900 / all.Height));
        System.Windows.Rect place = cell.Current.BoundingRectangle;
        Map point = Value(new Map { ["do"] = "at", ["x"] = (int)((place.X + 15 - all.X) * scale), ["y"] = (int)((place.Y + place.Height / 2 - all.Y) * scale) });
        Console.WriteLine(Json.Serialize(point));
        var figure = (Map)point["figure"];
        That((string)figure["value"] == "USD 1,250.00" && (string)figure["beside"] == "Harbor Inc" && (string)figure["heading"] == "Balance", "a press on the picture takes the figure");
        That(!Held(Value(To("press", Named(view, "Refresh"), ("approved", false)))), "Refresh is free");
        Map moved = Value(new Map { ["do"] = "figure", ["place"] = figure });
        That((string)moved["value"] == "USD 1,300.00" && moved["now"] == null, "the figure is found again in its new row");

        That(!Held(Value(To("press", Named(View(), "Details"), ("approved", false)))), "a dialog opens");
        Map dialog = View();
        That((string)dialog["title"] == "Customer details" && ((string)dialog["text"]).Contains("Opened in January"), "and is what AutoPilot sees");
        That(Held(Value(To("press", Named(dialog, "OK"), ("approved", false)))), "its OK waits for a person");
        Value(To("press", Named(dialog, "OK"), ("approved", true)));
        That((string)View()["title"] == "Sample Ledger", "then the ledger is back");

        Value(To("press", Named(View(), "File"), ("approved", false)));
        Map menu = View();
        That(Held(Value(To("press", Named(menu, "Delete all customers"), ("approved", false)))), "a risky menu entry waits for a person");
        Keep("5-menu");
        Value(To("press", Named(View(), "Customer list"), ("approved", false)));
        That(((string)View()["text"]).Contains("List opened"), "a harmless one is used");

        Ask(new Map { ["do"] = "open", ["program"] = key, ["may_fill"] = false });
        view = View();
        That(Held(Value(To("fill", Named(view, "Amount"), ("value", "9")))), "a task that only reads cannot fill a field");
        That(!Held(Value(To("fill", Named(view, "Search customers"), ("value", "Rose")))), "but it can search");
        That(Ask(To("press", new Map { ["kind"] = "button", ["name"] = "Other", ["ref"] = 1, ["type"] = "button" }, ("approved", true))).ContainsKey("error"), "a button that is not there any more is not pressed");

        ((InvokePattern)Find("AutoPilot is working", "stop").GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        Thread.Sleep(500);
        That((string)Ask(new Map { ["do"] = "view" })["error"] == "STOPPED", "the stop button stops the task");
        Ask(new Map { ["do"] = "close" });
        That(!Ask(new Map { ["do"] = "open", ["program"] = key, ["may_fill"] = true }).ContainsKey("error"), "a new task can begin");
        foreach (Process process in Process.GetProcessesByName("Sample")) { process.Kill(); process.WaitForExit(5000); }
        That(!Ask(new Map { ["do"] = "open", ["program"] = key, ["may_fill"] = true }).ContainsKey("error"), "a closed program is started");
        That(((string)View()["text"]).Contains("Rose Ltd"), "and used");
        Ask(new Map { ["do"] = "close" });
        foreach (Process process in Process.GetProcessesByName("Sample")) process.Kill();
    }
}
