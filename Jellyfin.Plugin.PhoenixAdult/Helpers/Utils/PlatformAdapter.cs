namespace PhoenixAdult.Helpers.Utils
{
    /// <summary>
    /// The one place that knows which host is running (Jellyfin or Emby):
    /// sites and providers use these members instead of their own <c>#if __EMBY__</c> blocks.
    /// The alias <c>PersonKind</c> is defined per host in GlobalUsings.
    /// </summary>
    internal static class PlatformAdapter
    {
        /// <summary>Person role for an actor.</summary>
        public static PersonKind Actor => PersonKind.Actor;

        /// <summary>Person role for a director.</summary>
        public static PersonKind Director => PersonKind.Director;

        /// <summary>Person role for a producer.</summary>
        public static PersonKind Producer => PersonKind.Producer;

        /// <summary>Person role when unknown.</summary>
        public static PersonKind UnknownPerson
#if __EMBY__
            => default;
#else
            => PersonKind.Unknown;
#endif
    }
}
