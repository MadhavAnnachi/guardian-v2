using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace Guardian.XR
{
    /// <summary>
    /// Bridge URL. A bad or non-ws URL is never used; the operator falls back to localhost.
    /// </summary>
    public static class GuardianConfig
    {
        public const string DefaultUrl = "ws://127.0.0.1:47471";

        public static string LoadBridgeUrl()
        {
            string fromFile;
            if (TryReadOverride(out fromFile))
            {
                if (IsWsUrl(fromFile)) return fromFile;
                Debug.LogWarning("Guardian: bridge_url.txt is not a ws:// URL; using " + DefaultUrl);
                return DefaultUrl;
            }

            TextAsset asset = Resources.Load<TextAsset>("GuardianBridgeUrl");
            if (asset != null)
            {
                string line = FirstLine(asset.text);
                if (IsWsUrl(line)) return line;
                if (line.Length > 0)
                    Debug.LogWarning("Guardian: GuardianBridgeUrl resource is not a ws:// URL; using " + DefaultUrl);
            }
            return DefaultUrl;
        }

        /// <summary>Writes the persistent override used by <see cref="LoadBridgeUrl"/>. Rejects non-ws URLs.</summary>
        public static void SaveOverride(string url)
        {
            if (!IsWsUrl(url))
            {
                Debug.LogWarning("Guardian: refused to save a bridge URL that is not ws://");
                return;
            }
            try
            {
                string path = OverridePath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, url.Trim() + "\n", new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Debug.LogWarning("Guardian: could not write bridge_url.txt: " + ex.Message);
            }
        }

        public static bool IsWsUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri)) return false;
            return uri.Scheme == "ws";
        }

        private static bool TryReadOverride(out string line)
        {
            line = null;
            try
            {
                string path = OverridePath();
                if (!File.Exists(path)) return false;
                line = FirstLine(File.ReadAllText(path));
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("Guardian: could not read bridge_url.txt: " + ex.Message);
                return false;
            }
        }

        private static string OverridePath()
        {
            return Path.Combine(Application.persistentDataPath, "bridge_url.txt");
        }

        private static string FirstLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            int cut = text.Length;
            int n = text.IndexOf('\n');
            int r = text.IndexOf('\r');
            if (n >= 0 && n < cut) cut = n;
            if (r >= 0 && r < cut) cut = r;
            string line = text.Substring(0, cut).Trim();
            if (line.Length > 0 && line[0] == '\uFEFF') line = line.Substring(1).Trim();
            return line;
        }
    }
}
