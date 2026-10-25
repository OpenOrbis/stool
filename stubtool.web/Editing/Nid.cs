using System.Security.Cryptography;
using System.Text;

namespace stubtool.web.Editing;

/// <summary>
/// Orbis NID encoding, mirrors stubtool's Utils.EncodeName
/// </summary>
public static class Nid
{
    private static readonly byte[] c_ImportIdKey = [0x51, 0x8D, 0x64, 0xA6, 0x35, 0xDE, 0xD8, 0xC1, 0xE6, 0xB0, 0x39, 0xB1, 0xC3, 0xE5, 0x52, 0x30];

    public static string Encode(string p_Name)
    {
        var s_Digest = SHA1.HashData([.. Encoding.UTF8.GetBytes(p_Name), .. c_ImportIdKey]);

        // Same byte order as stubtool: first 8 bytes of the digest, reversed on little endian hosts
        var s_FirstBytes = s_Digest[..8];
        if (BitConverter.IsLittleEndian)
            Array.Reverse(s_FirstBytes);

        return Convert.ToBase64String(s_FirstBytes).Replace('/', '-').TrimEnd('=');
    }
}
