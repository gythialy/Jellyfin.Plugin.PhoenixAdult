// Host enums: Jellyfin has PersonKind in Jellyfin.Data.Enums, Emby calls it PersonType.
#if __EMBY__
global using PersonKind = MediaBrowser.Model.Entities.PersonType;
#else
global using PersonKind = Jellyfin.Data.Enums.PersonKind;
#endif
