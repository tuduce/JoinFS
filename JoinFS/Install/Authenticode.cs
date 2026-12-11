#if !CONSOLE
using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace JoinFS.Install
{
    /// <summary>
    /// Is a downloaded installer signed, validly, by the expected publisher (docs/installer/installer-plan.md §4.3, D5,
    /// docs/installer/code-signing.md)? With no publisher to expect, every file passes.
    /// </summary>
    static class Authenticode
    {
        /// <summary>
        /// The publisher (the CN of the Certum code-signing certificate) a release's installer must be signed by. A build
        /// with it refuses unsigned updates, so every release after the first one carrying it must be signed.
        /// </summary>
        public const string ExpectedPublisher = "Open Source Developer Cristian Tuduce";

        /// <summary>
        /// True when <paramref name="publisher"/> is null, or when <paramref name="path"/> carries a valid Authenticode signature
        /// whose signer's common name is <paramref name="publisher"/>.
        /// </summary>
        public static bool IsSignedBy(string path, string publisher)
        {
            if (publisher == null)
                return true;
            if (!HasValidSignature(path))
                return false;

            try
            {
#pragma warning disable SYSLIB0057 // reads the signer of a signed file, which X509CertificateLoader does not
                using X509Certificate2 signer = new(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
                return string.Equals(signer.GetNameInfo(X509NameType.SimpleName, false), publisher, StringComparison.Ordinal);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>WinVerifyTrust's verdict on the file's embedded signature, without a revocation check (it may be offline).</summary>
        static bool HasValidSignature(string path)
        {
            IntPtr fileInfo = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
            IntPtr data = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_DATA>());
            IntPtr pathPtr = Marshal.StringToHGlobalUni(path);
            try
            {
                Marshal.StructureToPtr(new WINTRUST_FILE_INFO
                {
                    cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
                    pcwszFilePath = pathPtr,
                }, fileInfo, false);
                WINTRUST_DATA trust = new()
                {
                    cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                    dwUIChoice = WTD_UI_NONE,
                    fdwRevocationChecks = WTD_REVOKE_NONE,
                    dwUnionChoice = WTD_CHOICE_FILE,
                    pFile = fileInfo,
                    dwStateAction = WTD_STATEACTION_VERIFY,
                };
                Marshal.StructureToPtr(trust, data, false);

                Guid action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
                int result = WinVerifyTrust(IntPtr.Zero, ref action, data);

                // let WinVerifyTrust free what it kept
                trust = Marshal.PtrToStructure<WINTRUST_DATA>(data);
                trust.dwStateAction = WTD_STATEACTION_CLOSE;
                Marshal.StructureToPtr(trust, data, true);
                WinVerifyTrust(IntPtr.Zero, ref action, data);

                return result == 0;
            }
            finally
            {
                Marshal.FreeHGlobal(pathPtr);
                Marshal.FreeHGlobal(data);
                Marshal.FreeHGlobal(fileInfo);
            }
        }

        static readonly Guid WINTRUST_ACTION_GENERIC_VERIFY_V2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        const uint WTD_UI_NONE = 2;
        const uint WTD_REVOKE_NONE = 0;
        const uint WTD_CHOICE_FILE = 1;
        const uint WTD_STATEACTION_VERIFY = 1;
        const uint WTD_STATEACTION_CLOSE = 2;

        [StructLayout(LayoutKind.Sequential)]
        struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            public IntPtr pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, ref Guid pgActionID, IntPtr pWVTData);
    }
}
#endif
