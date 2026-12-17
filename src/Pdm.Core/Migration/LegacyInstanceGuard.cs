using System.Diagnostics.CodeAnalysis;

namespace Pdm.Migration;

/// <summary>
/// Eski sürümün (BoltFetch) çalışıp çalışmadığını eski tek-kopya mutex'inden anlar. Eski sürüm açıkken veri geçişi yapılmaz
/// (dosyalar kilitli/yazılıyor olabilir). PDM'nin kendisi de eski mutex'i tutar; böylece PDM açıkken eski sürüm ikinci kopya sayılır.
/// </summary>
public static class LegacyInstanceGuard
{
    /// <summary>
    /// Eski mutex var ve PDM'nin kendi mutex'i yoksa true (PDM çalışıyorsa eski mutex'i o tutuyordur; bu çakışma değildir).
    /// </summary>
    public static bool IsLegacyRunning(string legacyMutexName, string currentMutexName) =>
        Exists(legacyMutexName) && !Exists(currentMutexName);

    /// <summary>Eski mutex'i oluşturur/tutar (dönen nesne süreç boyunca saklanmalı); başarısızsa null.</summary>
    public static Mutex? TryHold(string legacyMutexName)
    {
        try
        {
            return new Mutex(false, legacyMutexName);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            return null;
        }
    }

    private static bool Exists(string name)
    {
        try
        {
            if (Mutex.TryOpenExisting(name, out var mutex))
            {
                mutex.Dispose();
                return true;
            }
        }
        catch (UnauthorizedAccessException)
        {
            return true; // var ama erişilemiyor (kısıtlı ACL): çalışıyor say
        }

        return false;
    }
}
