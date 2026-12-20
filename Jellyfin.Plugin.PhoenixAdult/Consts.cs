using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using PhoenixAdult.Helpers;

namespace PhoenixAdult
{
    public static class Consts
    {
        public const string DatabaseUpdateURL = "https://api.github.com/repos/gythialy/Jellyfin.Plugin.PhoenixAdult/contents/data";

        /// <summary>
        /// Image hosts that require a Referer, keyed by host.
        /// Derived from <see cref="ImageRefererDefaults"/> and used as a runtime fallback
        /// when no user rule matches.
        /// </summary>
        public static readonly IReadOnlyDictionary<string, string> ImageReferers = BuildImageReferers();

        private static IReadOnlyDictionary<string, string> BuildImageReferers()
        {
            var rules = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
            foreach (var rule in ImageRefererDefaults.Rules)
            {
                if (ImageRefererDefaults.TryParse(rule, out var host, out var referer))
                {
                    rules[host] = referer;
                }
            }

            return rules;
        }

#if __EMBY__
        public const string PluginInstance = "Emby.Plugins.PhoenixAdult";
#else
        public const string SentryDSN = "https://8379d0e7cc2c45d8b1b6928ab8ff84c0@o1140949.ingest.sentry.io/6198587";

        public const string PluginInstance = "Jellyfin.Plugin.PhoenixAdult";
#endif

        public static readonly string PluginVersion = $"{Plugin.Instance.Version} build {Helper.GetLinkerTime(Assembly.GetAssembly(typeof(Plugin))).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)}";
    }
}
