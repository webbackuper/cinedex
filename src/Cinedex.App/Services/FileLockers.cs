using System.Runtime.InteropServices;

namespace Cinedex.App.Services;

/// <summary>
/// Programmes qui gardent des fichiers ouverts (Windows, gestionnaire de redémarrage) : sert à dire à
/// l'utilisateur qui empêche un déplacement. Ailleurs, ou si Windows ne répond pas, la liste est vide.
/// </summary>
public static class FileLockers
{
    /// <summary>Noms des programmes qui utilisent un fichier du dossier (premier niveau), sans doublon.</summary>
    public static IReadOnlyList<string> InFolder(string folder)
    {
        if (!OperatingSystem.IsWindows() || !Directory.Exists(folder))
        {
            return [];
        }

        try
        {
            var files = Directory.EnumerateFiles(folder).Take(64).ToArray();
            return files.Length == 0 ? [] : Find(files);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string[] Find(string[] files)
    {
        var key = new string('\0', 64);
        if (NativeMethods.RmStartSession(out var session, 0, key) != 0)
        {
            return [];
        }

        try
        {
            if (NativeMethods.RmRegisterResources(session, (uint)files.Length, files, 0, IntPtr.Zero, 0, IntPtr.Zero) != 0)
            {
                return [];
            }

            uint count = 0;
            var result = NativeMethods.RmGetList(session, out var needed, ref count, null, out _);
            if (result != 234 || needed == 0) // ERROR_MORE_DATA : des programmes sont là.
            {
                return [];
            }

            var processes = new ProcessInfo[needed];
            count = needed;
            if (NativeMethods.RmGetList(session, out _, ref count, processes, out _) != 0)
            {
                return [];
            }

            return [.. processes.Take((int)count)
                .Select(p => p.AppName)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)];
        }
        finally
        {
            _ = NativeMethods.RmEndSession(session);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UniqueProcess
    {
        public int ProcessId;

        // FILETIME : deux mots de 32 bits, sans l'alignement sur 8 octets qu'imposerait un long.
        public uint StartTimeLow;
        public uint StartTimeHigh;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessInfo
    {
        public UniqueProcess Process;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string AppName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string ServiceShortName;

        public int ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;

        [MarshalAs(UnmanagedType.Bool)]
        public bool Restartable;
    }

    private static class NativeMethods
    {
#pragma warning disable SYSLIB1054 // Tableau de structures avec chaînes : DllImport reste le plus simple ici.
        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        internal static extern int RmStartSession(out uint sessionHandle, int sessionFlags, string sessionKey);

        [DllImport("rstrtmgr.dll")]
        internal static extern int RmEndSession(uint sessionHandle);

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        internal static extern int RmRegisterResources(uint session, uint files, string[] fileNames, uint applications, IntPtr processes, uint services, IntPtr serviceNames);

        [DllImport("rstrtmgr.dll")]
        internal static extern int RmGetList(uint session, out uint needed, ref uint count, [In, Out] ProcessInfo[]? processes, out uint rebootReasons);
#pragma warning restore SYSLIB1054
    }
}
