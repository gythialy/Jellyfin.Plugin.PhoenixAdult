using System;
using System.Collections.Concurrent;
using System.Linq.Expressions;
using PhoenixAdult.Sites;

namespace PhoenixAdult.Helpers.Utils
{
    /// <summary>
    /// Site id to handler instance. Type lookup and construction were done with reflection on
    /// every call; the constructor is compiled once per type instead.
    /// </summary>
    internal static class ProviderFactory
    {
        private static readonly ConcurrentDictionary<int, Func<IProviderBase>> Factories = new();

        public static IProviderBase Create(int siteId)
        {
            if (siteId < 0)
            {
                return null;
            }

            // A miss is not cached: a site id can appear after a database update.
            if (Factories.TryGetValue(siteId, out var cached))
            {
                return cached();
            }

            var factory = CreateFactory(siteId);
            if (factory == null)
            {
                return null;
            }

            return Factories.GetOrAdd(siteId, factory)();
        }

        private static Func<IProviderBase> CreateFactory(int siteId)
        {
            if (Database.SiteList.SiteIDList == null
                || !Database.SiteList.SiteIDList.TryGetValue(siteId, out var name)
                || string.IsNullOrEmpty(name))
            {
                return null;
            }

            var type = Type.GetType($"{typeof(Plugin).Namespace}.Sites.{name}", false, true);
            if (type == null || !typeof(IProviderBase).IsAssignableFrom(type) || type.IsAbstract)
            {
                return null;
            }

            var body = Expression.New(type);
            return Expression.Lambda<Func<IProviderBase>>(body).Compile();
        }

        /// <summary>Drop the cache after the site list changed.</summary>
        public static void Reset() => Factories.Clear();
    }
}
