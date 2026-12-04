using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.Text;

namespace Unboxed
{
    /// <summary>
    /// Loads the hardware -> software catalog. Order:
    /// 1. catalog.json next to the exe (for testing a new catalog),
    /// 2. the latest catalog from GitHub,
    /// 3. the copy built into the exe.
    /// </summary>
    public static class CatalogLoader
    {
        // Change this if the repository lives somewhere else.
        public const string RemoteUrl = "https://raw.githubusercontent.com/cutthroat361/Unboxed/main/catalog/catalog.json";
        private const string EmbeddedName = "Unboxed.catalog.json";

        /// <summary>Where the last catalog came from: "GitHub", "built-in copy" or "local file ...".</summary>
        public static string LastSource { get; private set; }

        public static Catalog Load(bool allowRemote)
        {
            var local = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "catalog.json");
            if (File.Exists(local))
            {
                var c = TryParse(File.ReadAllText(local, Encoding.UTF8), "local file " + local);
                if (c != null) return c;
            }

            if (allowRemote)
            {
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(RemoteUrl);
                    req.Timeout = 10000;
                    req.ReadWriteTimeout = 10000;
                    req.UserAgent = "Unboxed/" + Program.Version;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        var c = TryParse(reader.ReadToEnd(), "GitHub");
                        if (c != null) return c;
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn("Could not download the latest catalog (" + ex.Message + ") - using the built-in copy.");
                }
            }

            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedName))
            {
                if (s == null) throw new InvalidOperationException("Built-in catalog is missing from the exe.");
                using (var reader = new StreamReader(s, Encoding.UTF8))
                {
                    var c = TryParse(reader.ReadToEnd(), "built-in copy");
                    if (c == null) throw new InvalidOperationException("Built-in catalog could not be read.");
                    return c;
                }
            }
        }

        private static Catalog TryParse(string json, string source)
        {
            try
            {
                json = (json ?? "").TrimStart('﻿');
                var ser = new DataContractJsonSerializer(typeof(Catalog));
                using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                {
                    var c = (Catalog)ser.ReadObject(ms);
                    if (c == null || c.Packages == null || c.Rules == null)
                        throw new InvalidDataException("packages or rules missing");
                    LastSource = source;
                    Log.Info("Catalog v" + c.Version + " (" + c.Updated + ") loaded from " + source + ": " +
                             c.Packages.Count + " packages, " + c.Rules.Count + " rules.");
                    return c;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Catalog from " + source + " is not valid: " + ex.Message);
                return null;
            }
        }
    }
}
