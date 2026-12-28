// Copyright (c) 2026 DaKang233.
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace YaeAchievement;

internal static class GamePublisher
{
    // The elevated host may launch only the signed game client that the player confirmed.
    public static bool IsSupported(string executable)
    {
        if (!Path.IsPathFullyQualified(executable) || executable.StartsWith(@"\\", StringComparison.Ordinal) ||
            !string.Equals(Path.GetFullPath(executable), executable, StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(executable)) return false;
        string? publisher = Path.GetFileName(executable).ToUpperInvariant() switch
        {
            "YUANSHEN.EXE" => "miHoYo Co.,Ltd.",
            "GENSHINIMPACT.EXE" => "COGNOSPHERE PTE. LTD.",
            _ => null,
        };
        if (publisher is null || !HasValidSignature(executable)) return false;
        // X509CertificateLoader accepts certificate data, not a signed PE as input.
#pragma warning disable SYSLIB0057
        using var signature = X509Certificate.CreateFromSignedFile(executable);
#pragma warning restore SYSLIB0057
        using var signer = X509CertificateLoader.LoadCertificate(signature.GetRawCertData());
        return string.Equals(signer.GetNameInfo(X509NameType.SimpleName, false), publisher, StringComparison.OrdinalIgnoreCase);
    }

    private static unsafe bool HasValidSignature(string path)
    {
        var verify = new Guid("00aac56b-cd44-11d0-8cc2-00c04fc295ee");
        fixed (char* filePath = path)
        {
            var file = new TrustFile { Size = (uint)sizeof(TrustFile), Path = filePath };
            var data = new TrustData
            {
                Size = (uint)sizeof(TrustData),
                UiChoice = 2, // WTD_UI_NONE
                UnionChoice = 1, // WTD_CHOICE_FILE
                File = &file,
            };
            return WinVerifyTrust(-1, &verify, &data) == 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct TrustFile
    {
        internal uint Size;
        internal char* Path;
        internal nint Handle, KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct TrustData
    {
        internal uint Size;
        internal nint PolicyCallback, Sip;
        internal uint UiChoice, RevocationChecks, UnionChoice;
        internal TrustFile* File;
        internal uint StateAction;
        internal nint State, Url;
        internal uint Flags, Context;
        internal nint SignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern unsafe int WinVerifyTrust(nint window, Guid* action, TrustData* data);
}
