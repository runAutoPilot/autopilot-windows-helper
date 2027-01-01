using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace AutoPilot.Helper
{
    /// <summary>Kept in the person's own Windows profile. Windows encrypts the key for this person only.</summary>
    public sealed class Settings
    {
        public string Company { get; set; } = "";
        public string SealedToken { get; set; } = "";
        public List<ChosenProgram> Programs { get; set; } = new();

        static string FilePath(string folder) => Path.Combine(folder, "settings.json");
        string folder = "";

        public static Settings Load(string folder)
        {
            Settings? found = null;
            try { found = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(FilePath(folder))); }
            catch (Exception cause) when (cause is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException) { }
            found ??= new Settings();
            found.folder = folder;
            return found;
        }

        [ScriptIgnore]
        public string NotesFile => Path.Combine(folder, "problems.txt");

        /// <summary>A short list of technical problems, to send to support. It stays on this computer.</summary>
        public void Note(string text)
        {
            try
            {
                if (File.Exists(NotesFile) && new FileInfo(NotesFile).Length > 200_000) File.Delete(NotesFile);
                File.AppendAllText(NotesFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}");
            }
            catch (Exception cause) when (cause is IOException or UnauthorizedAccessException) { }
        }

        public void Save()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath(folder), new JavaScriptSerializer().Serialize(this));
        }

        /// <summary>Never written to the file as it is.</summary>
        [ScriptIgnore]
        public string? Token
        {
            get
            {
                try { return SealedToken.Length == 0 ? null : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(SealedToken), null, DataProtectionScope.CurrentUser)); }
                catch (Exception cause) when (cause is CryptographicException or FormatException) { return null; }
            }
        }

        public void Seal(string? token) =>
            SealedToken = token == null ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser));
    }
}
