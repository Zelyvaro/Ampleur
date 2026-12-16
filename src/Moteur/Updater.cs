using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Ampleur
{
    sealed class Release { public Version Version; public string Url, Sha256; public long Size; }

    /// <summary>Mise à jour depuis les releases GitHub : le fichier est vérifié, puis prend la place de l'ancien.</summary>
    static class Updater
    {
        public const string Repo = "PrimeSyntaxTiktok/Ampleur";
        public static Version Current { get { var v = Assembly.GetExecutingAssembly().GetName().Version; return new Version(v.Major, v.Minor, v.Build); } }

        static HttpWebResponse Get(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var q = (HttpWebRequest)WebRequest.Create(url);
            q.UserAgent = "Ampleur"; q.Timeout = q.ReadWriteTimeout = 20000;
            return (HttpWebResponse)q.GetResponse();
        }

        /// <summary>Dernière version publiée, ou null si celle-ci est déjà à jour ou si la release n'est pas vérifiable.</summary>
        public static Release Check(Version current)
        {
            using (var r = Get("https://api.github.com/repos/" + Repo + "/releases/latest"))
            using (var s = new StreamReader(r.GetResponseStream())) return Parse(s.ReadToEnd(), current);
        }

        public static Release Parse(string json, Version current)
        {
            var j = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(json);
            var tag = Regex.Match(Convert.ToString(j["tag_name"]), @"^v(\d+\.\d+\.\d+)$");
            if (!tag.Success) return null;
            var v = new Version(tag.Groups[1].Value);
            if (v <= current) return null;
            var a = ((IEnumerable)j["assets"]).Cast<Dictionary<string, object>>().FirstOrDefault(x => (string)x["name"] == "Ampleur.exe");
            if (a == null) return null;
            string url = (string)a["browser_download_url"], digest = a.TryGetValue("digest", out var d) ? d as string : null;
            // Sans empreinte, ou si le lien sort du dépôt, on ne télécharge rien.
            if (digest == null || !Regex.IsMatch(digest, "^sha256:[0-9a-f]{64}$") || !url.StartsWith("https://github.com/" + Repo + "/releases/download/", StringComparison.Ordinal)) return null;
            return new Release { Version = v, Url = url, Sha256 = digest.Substring(7), Size = Convert.ToInt64(a["size"]) };
        }

        public static byte[] Download(Release rel)
        {
            if (rel.Size > 100 << 20) throw new InvalidDataException();
            using (var r = Get(rel.Url)) using (var s = r.GetResponseStream()) using (var m = new MemoryStream())
            {
                var b = new byte[81920]; int n;
                while ((n = s.Read(b, 0, b.Length)) > 0) { m.Write(b, 0, n); if (m.Length > 100 << 20) throw new InvalidDataException(); }
                return m.ToArray();
            }
        }

        /// <summary>Windows laisse renommer un programme en cours : l'ancien est mis de côté, et remis en place au moindre souci.</summary>
        public static void Swap(string exe, byte[] data, string sha256)
        {
            using (var h = SHA256.Create())
                if (!string.Equals(BitConverter.ToString(h.ComputeHash(data)).Replace("-", ""), sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Fichier téléchargé incorrect");
            string fresh = exe + ".nouveau", old = exe + ".ancien";
            File.WriteAllBytes(fresh, data);
            if (File.Exists(old)) File.Delete(old);
            File.Move(exe, old);
            try { File.Move(fresh, exe); }
            catch { File.Move(old, exe); throw; }
        }

        public static void CleanUp(string exe)
        {
            foreach (var f in new[] { exe + ".ancien", exe + ".nouveau" }) try { if (File.Exists(f)) File.Delete(f); } catch { }
        }
    }
}
