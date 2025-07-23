using stubtool.Parsing;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Diagnostics;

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
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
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

        /// <summary>
        /// Reads a null terminated string
        /// 
        /// Extension function to add functionality to BinaryReader
        /// </summary>
        /// <param name="p_Reader">BinaryReader opened to position to start reading null terminated string</param>
        /// <returns>String that was read</returns>
        public static string ReadNullTerminatedString(this BinaryReader p_Reader)
        {
            // Create a string to hold our final read information
            var s_String = string.Empty;

            // Read out our string one character at a time
            char x;
            while ((x = p_Reader.ReadChar()) != '\0')
                s_String += x;
            
            // Return our final string
            return s_String;
        }

        /// <summary>
        /// Seek a binary reader stream
        /// 
        /// Extension function to add functionality to BinaryReader
        /// </summary>
        /// <param name="p_Reader">BinaryReader to seek</param>
        /// <param name="p_Offset">Offset to seek</param>
        /// <param name="p_Origin">Origin point</param>
        /// <returns>Position of reader</returns>
        public static long Seek(this BinaryReader p_Reader, long p_Offset, SeekOrigin p_Origin)
        {
            return p_Reader.BaseStream.Seek(p_Offset, p_Origin);
        }

        /// <summary>
        /// Check if clang is installed on user sys
        /// </summary> 
        public static bool CheckForClang()
        {
            bool s_ClangInstalled = false;

            try
            {
                // Create new process creation information
                var s_ClangCheckStartInfo = new ProcessStartInfo()
                {
                    FileName = "clang",
                    Arguments = "--version",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                // Start the process
                using var s_ClangProcess = Process.Start(s_ClangCheckStartInfo);

                // Validate process was created
                if (s_ClangProcess is null)
                    return s_ClangInstalled;
                
                // Wait for the process to close
                s_ClangProcess.WaitForExit();

                // Check the return code
                s_ClangInstalled = s_ClangProcess.ExitCode == 0;
            }
            catch 
            {
                return false;
            }

            return s_ClangInstalled;
        }

        /// <summary>
        /// Check if llvm-ar is installed on user sys
        /// </summary> 
        public static bool CheckForLLVMar()
        {
            bool s_LLVMar_Installed = false;

            try
            {
                // Create new process creation information
                var s_LLVMar_CheckStartInfo = new ProcessStartInfo()
                {
                    FileName = "llvm-ar",
                    Arguments = "--version",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                // Start the process
                using var s_LLVMar_Process = Process.Start(s_LLVMar_CheckStartInfo);

                // Validate process was created
                if (s_LLVMar_Process is null)
                    return s_LLVMar_Installed;
                
                // Wait for the process to close
                s_LLVMar_Process.WaitForExit();

                // Check the return code
                s_LLVMar_Installed = s_LLVMar_Process.ExitCode == 0;
            }
            catch 
            {
                return false;
            }

            return s_LLVMar_Installed;
        }

        /// <summary>
        /// This funtion will convert unknown NID to hex so the function doesnt have syntax symbols 
        /// </summary>
        /// <param name="p_UnknownNID">Unknown Import ID</param>
        /// <returns>Hex String</returns>
        public static string StringToHex(string p_UnknownNID)
        {
            var s_Chars = p_UnknownNID.ToCharArray();
            var s_Hex = new StringBuilder(s_Chars.Length * 2);

            foreach (char s_Char in s_Chars)
                s_Hex.AppendFormat("{0:X2}", (int)s_Char);

            return s_Hex.ToString();
        }
    }

}
