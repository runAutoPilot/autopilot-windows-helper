using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace AutoPilot.Helper
{
    /// <summary>What the helper refuses or holds back, whatever the server asks.</summary>
    public static class Rules
    {
        /// <summary>A name with one of these may change something.</summary>
        static readonly Regex Risky = new(
            @"\b(?:accept|add|adjust|agree|allow|apply|approve|authori[sz]e|book|buy|cancel (?:order|invoice|payment|subscription)|change|checkout|commit|confirm|create|delete|deposit|disable|discard|donate|email|enable|erase|exit|export|fax|finali[sz]e|import|install|issue|log ?off|log ?out|mail|merge|order|overwrite|pay|place|post|print|process|publish|purchase|quit|reconcile|record|refund|reject|release|remove|rename|replace|reset|restart|restore|reverse|run|save|send|shut ?down|sign ?off|sign ?out|submit|subscribe|sync|transfer|uninstall|unsubscribe|update|upgrade|upload|void|withdraw|write ?off)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>A button is free only when every word of its name is one of these.</summary>
        static readonly HashSet<string> Safe = new(
            ("zero one two three four five six seven eight nine plus minus multiply divide by equals decimal separator percent clear entry backspace " +
             "a an the and of for to in on all my this last current search find filter sort refresh reload next previous prev back forward up down left right first more less " +
             "show hide view open close cancel expand collapse zoom help home menu tab page list details detail overview summary center centre dashboard select " +
             "report reports customer customers client clients supplier suppliers vendor vendors invoice invoices bill bills account accounts banking bank company employees employee " +
             "inventory item items product products sales purchases expenses income profit loss balance sheet trial ledger general cash flow aging ageing receivable receivables payable payables " +
             "transaction transactions journal chart budget budgets tax period month quarter year today week date calendar settings drop button line column row").Split(' '),
            StringComparer.OrdinalIgnoreCase);

        /// <summary>Choosing one of these only shows something.</summary>
        static readonly HashSet<string> ChosenOnly = new() { "dataitem", "listitem", "tabitem", "treeitem" };

        static readonly Regex SearchField = new(@"\b(?:search|find|filter|look ?up|go to|from|to|as of|date)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// Programs that reach everything else on the computer, hold secrets, or are better served by web tasks.
        /// </summary>
        static readonly HashSet<string> Never = new(
            ("autopilothelper cmd powershell powershell_ise pwsh windowsterminal openconsole conhost wt wscript cscript mshta bash wsl ubuntu python pythonw node " +
             "explorer regedit mmc taskmgr systemsettings control procexp msconfig services perfmon eventvwr gpedit secpol rundll32 msiexec " +
             "chrome msedge firefox brave opera vivaldi iexplore arc msedgewebview2 tor " +
             "1password bitwarden keepass keepassxc lastpass dashlane nordpass enpass protonpass credentialuibroker consent logonui lockapp " +
             "mstsc msrdc teamviewer anydesk putty winscp vmconnect virtualboxvm vmware textinputhost shellexperiencehost startmenuexperiencehost searchhost").Split(' '),
            StringComparer.OrdinalIgnoreCase);

        /// <summary>Menus in other languages cannot be judged, so there every unknown name is held back.</summary>
        public static bool English { get; set; } = CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == "en";

        /// <summary>True when a person has to say yes before this is pressed.</summary>
        public static bool NeedsPerson(string name, string type)
        {
            if (ChosenOnly.Contains(type)) return false;
            string plain = Regex.Replace(name.Replace("&", ""), @"\t.*|\b(?:Ctrl|Alt|Shift)\+\S+|\(\w\)", " ");
            if (Risky.IsMatch(plain)) return true;
            string[] words = Regex.Split(plain, @"[^\p{L}\p{N}]+").Where(word => word.Length > 0).ToArray();
            if (words.Length == 0) return true;
            if (words.All(word => Safe.Contains(word) || (words.Length > 1 && word.All(char.IsDigit)))) return false;
            return type != "menuitem" || !English || plain.Any(letter => letter > 0x024F);
        }

        public static bool IsSearchField(string name) => SearchField.IsMatch(name);

        public static bool MayChoose(string path)
        {
            string file = Path.GetFileNameWithoutExtension(path);
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
            bool partOfWindows = path.StartsWith(windows, StringComparison.OrdinalIgnoreCase)
                && !Regex.IsMatch(file, "^(?:notepad|calc|win32calc|mspaint|write)$", RegexOptions.IgnoreCase);
            return path.Length > 0 && !Never.Contains(file) && !partOfWindows;
        }

        /// <summary>The same after an update, which changes the version in the folder of a Store program.</summary>
        public static string Key(string path) =>
            Regex.Replace(path, @"(\\WindowsApps\\[^\\_]+)_[^\\]*\\", "$1\\", RegexOptions.IgnoreCase).ToLowerInvariant();
    }

    /// <summary>A reason the server knows and explains to the person.</summary>
    public sealed class Problem : Exception
    {
        public string Code { get; }
        public Problem(string code) : base(code) => Code = code;
    }
}
