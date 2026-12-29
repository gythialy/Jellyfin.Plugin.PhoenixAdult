using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.Tasks;
using PhoenixAdult.Helpers;
using PhoenixAdult.Helpers.Utils;
using PhoenixAdult.Sites;

namespace PhoenixAdult.ScheduledTasks
{
    public class JavDBKeepAlive : IScheduledTask
    {
        private const string HomeUrl = "https://javdb.com/";

        public string Key => Plugin.Instance.Name + "JavDBKeepAlive";

        public string Name => "JavDB Session Keep-Alive";

        public string Description => "Visit JavDB once to keep the configured session cookie alive";

        public string Category => Plugin.Instance.Name;

#if __EMBY__
        public async Task Execute(CancellationToken cancellationToken, IProgress<double> progress)
#else
        public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
#endif
        {
            await Task.Yield();
            progress?.Report(0);

            var cookies = SiteJavDB.GetCookies();
            if (cookies == null)
            {
                return;
            }

            try
            {
                using var response = await HTTP.Request(HomeUrl, cancellationToken, null, cookies).ConfigureAwait(false);
                Logger.Info($"[JavDB] Session keep-alive visit returned {(int)response.StatusCode}");

                if (response.Content != null && SiteJavDB.IsAccountSuspended(HTML.ElementFromString(response.Content)))
                {
                    Logger.Warning("[JavDB] The JavDB account is temporarily suspended for scraping; a new cookie will not help until the suspension lifts.");
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                Logger.Warning($"[JavDB] Session keep-alive visit failed: {e.Message}");
            }

            progress?.Report(100);
        }

        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        {
            yield return new TaskTriggerInfo
            {
#if __EMBY__
                Type = TaskTriggerInfo.TriggerInterval,
#else
                Type = TaskTriggerInfoType.IntervalTrigger,
#endif
                IntervalTicks = TimeSpan.FromHours(6).Ticks,
            };
        }
    }
}
