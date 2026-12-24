using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Anemos.Setup
{
    /// <summary>
    /// A folder that only administrators can change. Anemos has their rights, so files that other programs can replace would be a way to misuse it.
    /// The permissions are not enough: any user can create a folder in ProgramData before Anemos does, and its owner can always change them back.
    /// </summary>
    internal static class SafeFolder
    {
        public static readonly SecurityIdentifier Administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        public static readonly SecurityIdentifier Users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        private static readonly SecurityIdentifier LocalSystem = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);

        private const uint ReadControl = 0x00020000, ReadAttributes = 0x80, BackupSemantics = 0x02000000, OpenReparsePoint = 0x00200000;
        private const int FileObject = 1, OwnerInformation = 1;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string name, uint access, FileShare share, IntPtr security, FileMode mode, uint flags, IntPtr template);

        [DllImport("advapi32.dll")]
        private static extern int GetSecurityInfo(SafeFileHandle handle, int type, int what, out IntPtr owner, IntPtr group, IntPtr access, IntPtr audit, out IntPtr descriptor);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);

        /// <summary>
        /// Creates the folder, or sets its permissions again. One that belongs to somebody else, or that is a link to another place, is renamed and never used.
        /// It throws when the folder cannot be made safe.
        /// </summary>
        /// <param name="reader">Who can read it, besides the owner and Windows.</param>
        /// <param name="owner">The administrators. Only the tests use another one.</param>
        /// <returns>The new name of a folder that was not safe, or null.</returns>
        public static string Prepare(string folder, SecurityIdentifier reader, SecurityIdentifier owner)
        {
            var security = new DirectorySecurity();
            security.SetOwner(owner);
            security.SetAccessRuleProtection(true, false);
            const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            void Allow(SecurityIdentifier who, FileSystemRights rights) => security.AddAccessRule(new FileSystemAccessRule(who, rights, inherit, PropagationFlags.None, AccessControlType.Allow));
            Allow(LocalSystem, FileSystemRights.FullControl);
            Allow(owner, FileSystemRights.FullControl);
            Allow(reader, FileSystemRights.ReadAndExecute);

            string aside = null;
            if (Directory.Exists(folder) || File.Exists(folder))
            {
                using (var held = Hold(folder))
                    if (IsSafe(folder, held, owner))
                    {
                        Directory.SetAccessControl(folder, security);
                        return null;
                    }
                aside = $"{folder}.untrusted-{DateTime.UtcNow.Ticks}";
                Directory.Move(folder, aside);
            }
            Directory.CreateDirectory(folder, security);
            // CreateDirectory does not say that another program was faster.
            if (!IsSafe(folder, owner)) throw new UnauthorizedAccessException($"The folder {folder} belongs to another user.");
            return aside;
        }

        /// <summary>The folder belongs to the administrators or to Windows, and it is not a link to another place.</summary>
        public static bool IsSafe(string folder, SecurityIdentifier owner)
        {
            using (var held = Hold(folder)) return IsSafe(folder, held, owner);
        }

        /// <summary>While this is open, nobody can put another folder in its place. It opens a link itself, and not the place where it goes.</summary>
        private static SafeFileHandle Hold(string folder) =>
            CreateFile(folder, ReadControl | ReadAttributes, FileShare.ReadWrite, IntPtr.Zero, FileMode.Open, BackupSemantics | OpenReparsePoint, IntPtr.Zero);

        private static bool IsSafe(string folder, SafeFileHandle held, SecurityIdentifier owner)
        {
            if (held.IsInvalid || GetSecurityInfo(held, FileObject, OwnerInformation, out IntPtr sid, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out IntPtr descriptor) != 0) return false;
            try
            {
                var actual = new SecurityIdentifier(sid);
                if (actual != owner && actual != LocalSystem) return false;
            }
            finally { LocalFree(descriptor); }
            // Read last: only the owner could change it, and that one is trusted now.
            return (File.GetAttributes(folder) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == FileAttributes.Directory;
        }
    }
}
