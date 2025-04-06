using stubtool.Parsing;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace stubtool
{
    /// <summary>
    /// General utility functions to help out this program
    /// </summary>
    public static class Utils
    {
        /// <summary>
        /// The import ID suffix key
        /// </summary>
        private static byte[] c_ImportIdKey = { 0x51, 0x8D, 0x64, 0xA6, 0x35, 0xDE, 0xD8, 0xC1, 0xE6, 0xB0, 0x39, 0xB1, 0xC3, 0xE5, 0x52, 0x30 };

        /// <summary>
        /// Serialization options for JSON, including custom serializers
        /// </summary>
        public static JsonSerializerOptions SerializerOptions => new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters =
            {
                new SemanticVersionConverter()
            },
        };

        /// <summary>
        /// This function will handle everything required to convert a name to a NID
        /// </summary>
        /// <param name="p_Name">Input name</param>
        /// <returns>NID encoded string</returns>
        public static string EncodeName(string p_Name)
        {
            // Get the UTF-8 string as bytes
            var s_NameBytes = Encoding.UTF8.GetBytes(p_Name);

            // Create a new buffer to hash that contains the import id key, and the bytes
            var s_Data = new byte[s_NameBytes.Length + c_ImportIdKey.Length];

            // Copy the name first
            Buffer.BlockCopy(s_NameBytes, 0, s_Data, 0, s_NameBytes.Length);

            // Copy the import id key suffix
            Buffer.BlockCopy(c_ImportIdKey, 0, s_Data, s_NameBytes.Length, c_ImportIdKey.Length);
            
            // Create a new SHA1 hash of the combined data
            var s_Sha1 = SHA1.Create();
            var s_Digest = s_Sha1.ComputeHash(s_Data);

            // Copy out the first 8 bytes
            var s_FirstBytes = new byte[8];
            Buffer.BlockCopy(s_Digest, 0, s_FirstBytes, 0, s_FirstBytes.Length);

            // Validate we are running this on a LittleEndian based computer, otherwise reverse the array
            if (BitConverter.IsLittleEndian)
                Array.Reverse(s_FirstBytes);

            // Convert the result to a base64 string, replacing '/' with '-' and removing all of the '=' that are usually used for padding in a base64 string
            return Convert.ToBase64String(s_FirstBytes).Replace('/', '-').TrimEnd('=');
        }

        /// <summary>
        /// Helper function to validate a version format follows 00.00 or 0.00 format
        /// </summary>
        /// <param name="p_Version">Input version string</param>
        /// <returns>True if valid, false otherwise</returns>
        public static bool IsValidVersionFormat(string p_Version)
        {
            // Create a new regex pattern
            const string c_Pattern = @"^\d{1,2}\.\d{2}$";

            // Create a new regex parser
            var s_Regex = new Regex(c_Pattern);

            // Check to see if it's a proper match
            return s_Regex.IsMatch(p_Version);
        }

        public static string ReadNullTerminatedString(this BinaryReader p_Reader)
        {
            var s_String = string.Empty;
            char x = '\0';

            while ((x = p_Reader.ReadChar()) != '\0')
                s_String += x;
            
            return s_String;
        }

        public static long Seek(this BinaryReader p_Reader, long p_Offset, SeekOrigin p_Origin)
        {
            return p_Reader.BaseStream.Seek(p_Offset, p_Origin);
        }
        /// <summary>
        /// Check if clang is installed on user sys
        /// </summary> 
        public static bool CheckForClang()
        {
            try{
                    var clangCheck = new ProcessStartInfo();
                    clangCheck.FileName = "clang";
                    clangCheck.Arguments = "--version";
                    clangCheck.RedirectStandardOutput = true;
                    clangCheck.UseShellExecute = false;
                    clangCheck.CreateNoWindow = true;

                    using var process = Process.Start(clangCheck);

                    process.WaitForExit();

                    var returnCode = process.ExitCode;
                    Console.WriteLine($"Exit code: {returnCode}");

                    if(returnCode != 0)
                    {
                        return false;
                    }
            }
            catch {
                return false;

            }

            return true;
        }


        /// <summary>
        ///     This funtion wil covert unkown NID to hex
        ///     so the function doesnt have syntax symbols 
        /// </summary>
        public static string StringToHex(string unkownNID){
                char[] chars = unkownNID.ToCharArray();
                StringBuilder hex = new StringBuilder(chars.Length * 2);

                foreach (char c in chars)
                {
                    hex.AppendFormat("{0:X2}", (int)c);
                }

                return hex.ToString();
            }
    }

}
