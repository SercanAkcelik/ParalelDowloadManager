namespace BoltFetch.Settings;

/// <summary>Aynı bitmemiş indirme listede varken onay penceresindeki varsayılan seçim (Ask: önceden işaretli seçim yok, varsayılan "mevcudu göster").</summary>
public enum DuplicateInListAction
{
    Ask = 0,
    ShowExisting,
    AddNumbered,
}

/// <summary>Hedefte aynı adlı dosya varken (ya da bitmiş aynı indirme listede) onay penceresindeki varsayılan seçim.</summary>
public enum ExistingFileAction
{
    Ask = 0,
    AddNumbered,
    Overwrite,
}
