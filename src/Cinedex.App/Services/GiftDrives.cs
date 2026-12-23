using System.Runtime.InteropServices;
using Cinedex.Core.Localization;
using Microsoft.Win32.SafeHandles;

namespace Cinedex.App.Services;

/// <summary>Un volume branché, tel que la liste des disques cadeau le voit.</summary>
public sealed record GiftDriveCandidate(
    string Root,
    string? Name,
    string? Format,
    long FreeBytes,
    DriveType Type,
    bool IsReady,
    bool IsSystem,
    bool IsUsb,
    string? NotReadyReason = null);

/// <summary>
/// Les disques où peut aller un coffret : seulement ceux branchés en USB (clés, et disques durs externes, que
/// Windows classe parmi les disques fixes). Les partitions du disque interne, le réseau, les lecteurs de
/// CD et les disques virtuels en mémoire n'y figurent pas. Le bus d'un volume se lit sous Windows avec
/// IOCTL_STORAGE_QUERY_PROPERTY ; ailleurs, seuls les supports amovibles sont proposés.
/// </summary>
public static partial class GiftDrives
{
    /// <summary>Volumes à proposer, dans l'ordre des lettres ; un disque USB pas prêt reste listé, avec la raison.</summary>
    public static IReadOnlyList<GiftDriveCandidate> Select(IEnumerable<GiftDriveCandidate> candidates) =>
        [.. candidates
            .Where(c => !c.IsSystem && c.Type is not (DriveType.Network or DriveType.CDRom or DriveType.Ram or DriveType.NoRootDirectory))
            .Where(c => c.IsUsb || c.Type == DriveType.Removable)
            .OrderBy(c => c.Root, StringComparer.OrdinalIgnoreCase)];

    /// <summary>Les volumes branchés, avec leur bus ; aucune exception ne fait disparaître un disque de la liste.</summary>
    public static IReadOnlyList<GiftDriveCandidate> Scan()
    {
        var system = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? string.Empty;
        var list = new List<GiftDriveCandidate>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            var root = drive.Name;
            DriveType type;
            try
            {
                type = drive.DriveType;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            var isSystem = system.Length > 0 && string.Equals(root, system, StringComparison.OrdinalIgnoreCase);
            var isUsb = !isSystem && type is DriveType.Fixed or DriveType.Removable && IsUsb(root);
            string? name = null, format = null, reason = null;
            long free = 0;
            var ready = false;
            try
            {
                ready = drive.IsReady;
                if (ready)
                {
                    name = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? null : drive.VolumeLabel;
                    format = drive.DriveFormat;
                    free = drive.AvailableFreeSpace;
                }
                else
                {
                    reason = Tr.T("pas prêt : disque en veille, non formaté ou en cours d'éjection");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                ready = false;
                reason = ex.Message;
            }

            list.Add(new GiftDriveCandidate(root, name, format, free, type, ready, isSystem, isUsb, reason));
        }

        return list;
    }

    /// <summary>Vrai si le volume est porté par un disque USB (Windows) ; faux ailleurs ou en cas de doute.</summary>
    public static bool IsUsb(string root)
    {
        if (!OperatingSystem.IsWindows() || root.Length < 2 || root[1] != ':')
        {
            return false;
        }

        try
        {
            using var handle = NativeMethods.CreateFileW($@"\\.\{root[0]}:", 0, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                return false;
            }

            var query = new StoragePropertyQuery { PropertyId = 0, QueryType = 0 };
            return NativeMethods.DeviceIoControl(
                       handle, IoctlStorageQueryProperty, ref query, Marshal.SizeOf<StoragePropertyQuery>(),
                       out var descriptor, Marshal.SizeOf<StorageDeviceDescriptor>(), out _, IntPtr.Zero)
                   && descriptor.BusType == BusTypeUsb;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or IOException)
        {
            return false;
        }
    }

    private const uint IoctlStorageQueryProperty = 0x002D1400;
    private const uint FileShareReadWrite = 0x3;
    private const uint OpenExisting = 3;
    private const int BusTypeUsb = 7;

    [StructLayout(LayoutKind.Sequential)]
    private struct StoragePropertyQuery
    {
        public int PropertyId;
        public int QueryType;
        public byte AdditionalParameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StorageDeviceDescriptor
    {
        public uint Version;
        public uint Size;
        public byte DeviceType;
        public byte DeviceTypeModifier;
        public byte RemovableMedia;
        public byte CommandQueueing;
        public uint VendorIdOffset;
        public uint ProductIdOffset;
        public uint ProductRevisionOffset;
        public uint SerialNumberOffset;
        public int BusType;
        public uint RawPropertiesLength;
        public byte RawDeviceProperties;
    }

    private static partial class NativeMethods
    {
        [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
        internal static partial SafeFileHandle CreateFileW(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool DeviceIoControl(
            SafeFileHandle device, uint ioControlCode, ref StoragePropertyQuery inBuffer, int inBufferSize,
            out StorageDeviceDescriptor outBuffer, int outBufferSize, out int bytesReturned, IntPtr overlapped);
    }
}
