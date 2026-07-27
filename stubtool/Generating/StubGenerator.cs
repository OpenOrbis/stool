using stubtool.Stubs;
using System.Management.Automation;
using System.Diagnostics;
using System.Threading.Tasks;
using stubtool.Parsing.LibDoc;

namespace stubtool.Generating
{
    /// <summary>
    /// This class handles the creation of the assemby .S and shared objects .so
    ///
    /// This will need to go along side the Doxygen Generator to have a working set of stubs
    /// </summary>
    internal class StubGenerator
    {
        /// <summary>
        /// Output path to place genereated objects
        /// </summary>
        public string OutputPath { get; protected set; }

        /// <summary>
        /// Is the generation process quiet or verbose
        /// </summary>
        public bool Quiet { get; protected set; }

        /// <summary>
        /// The current list of shareed objects to generate from
        /// </summary>
        protected readonly IEnumerable<SharedObjectModule> SharedObjects;

        /// <summary>
        /// Constructor for StubGenerator
        /// </summary>
        /// <param name="p_Objects">The enumerable of objects to generate assembly stubs from</param>
        /// <param name="p_OutputPath">The output path to place all of the generated stubs</param>
        /// <param name="p_Quiet">Should this be a quiet process or verbose</param>
        public StubGenerator(IEnumerable<SharedObjectModule> p_Objects, string p_OutputPath, bool p_Quiet = false)
        {
            OutputPath = p_OutputPath;
            Quiet = p_Quiet;
            SharedObjects = p_Objects;
        }

        public bool Generate()
        {
            /*
                Steps:
                    - Check for clang
                    - For each module (in parallel, they're independent):
                        - Write one .S per stub symbol (not per library)
                        - Batch-compile all of a module's stub .S files in one clang invocation
                    - Archive each module's compiled stubs into <module>_stub.a
            */

            if(!Utils.CheckForClang())
            {
                Console.WriteLine($"[ERROR] Utils.CheckForClang() failed. Make sure clang is properly installed!");
                return false;
            }

            // Log how many shared object stubs we are compliling
            if (!Quiet)
                Console.WriteLine($"Compiling ({SharedObjects.Count()}) shared object stubs...");

            // Modules are independent of each other, so generate/compile them in parallel -
            // splitting to one file per symbol multiplies total file I/O even though the
            // per-module process count stays flat, so parallelism keeps wall-clock time sane.
            var s_FailedModule = string.Empty;
            var s_Lock = new object();

            Parallel.ForEach(SharedObjects, (l_SharedObject, p_LoopState) =>
            {
                if (!GenereateSharedObjectModule(l_SharedObject))
                {
                    lock (s_Lock)
                    {
                        if (string.IsNullOrEmpty(s_FailedModule))
                            s_FailedModule = l_SharedObject.Name;
                    }

                    p_LoopState.Stop();
                }
            });

            if (!string.IsNullOrEmpty(s_FailedModule))
            {
                Console.WriteLine($"Could not generate and compile {s_FailedModule}.");
                return false;
            }

            if (!ArchiveSharedObjects())
            {
                Console.WriteLine("Could not archive shared object stubs.");
                return false;
            }

            return true;
        }

        /// <summary>
        /// Generates and compiles the stubs for a single shared object (module)
        ///
        /// Every exported library's symbols are written out as one .S file per symbol so that
        /// ordinary archive-member-level linking only pulls in the symbols a project actually
        /// references, then all of a module's stub sources are compiled together in as few clang
        /// invocations as possible (one, unless the response file mechanism itself needs to fall
        /// back).
        /// </summary>
        /// <param name="p_Module">SharedObjectModule</param>
        private bool GenereateSharedObjectModule(SharedObjectModule p_Module)
        {
            var s_SharedObjectModulePath = Path.Combine(OutputPath, p_Module.FileName);
            if (!Directory.Exists(s_SharedObjectModulePath))
                Directory.CreateDirectory(s_SharedObjectModulePath);

            var s_StubSourcePaths = new List<string>();

            // Iterate each library in the shared object, writing one .S per stub symbol
            foreach (var l_Library in p_Module.Libraries)
            {
                // Skip over any libraries that are not exported
                if (!l_Library.Exported)
                    continue;

                s_StubSourcePaths.AddRange(GenerateSharedObjectLibrarySource(s_SharedObjectModulePath, l_Library, p_Module.FileName));
            }

            if (s_StubSourcePaths.Count == 0)
                return true;

            // Compile every stub symbol source generated for this module in one batched invocation
            return CompileSharedObjectModuleStubs(s_SharedObjectModulePath, s_StubSourcePaths);
        }

        /// <summary>
        /// Writes one .S file per stub symbol in the given library (instead of one .S file for
        /// the whole library). Each file still declares exactly one
        /// .openorbis.finfo.&lt;module&gt;/.openorbis.fstubs.&lt;library&gt; section pair, so
        /// downstream module/library resolution by section name is unaffected - it just now also
        /// means one file per symbol, which is the point: a static archive can only choose whole
        /// members, so giving each symbol its own member lets the linker pull in exactly the
        /// symbols a project references.
        /// </summary>
        /// <returns>The full paths of every .S file written for this library</returns>
        private List<string> GenerateSharedObjectLibrarySource(string p_OutputPath, SharedObjectLibrary p_Library, string p_ModuleName)
        {
            var s_GeneratedPaths = new List<string>();

            // Iterate through all symbols, one file per symbol
            foreach (var s_Symbol in p_Library.Symbols)
            {
                if (!IsKnownSymbolType(s_Symbol))
                {
                    if (!Quiet)
                        Console.WriteLine($"Unknown Symbol Type for ({s_Symbol.Name}, {s_Symbol.EncodedId}), skipping...");
                    continue;
                }

                var s_FilePath = GetStubPath(p_OutputPath, p_Library.Name, s_Symbol.Name);

                WriteSharedObjectSymbolSource(s_FilePath, p_Library, p_ModuleName, s_Symbol);

                s_GeneratedPaths.Add(s_FilePath);
            }

            return s_GeneratedPaths;
        }

        private static bool IsKnownSymbolType(SharedObjectSymbol p_Symbol)
        {
            return p_Symbol is SharedObjectSymbolFunction or SharedObjectSymbolData or SharedObjectSymbolStruct or SharedObjectSymbolTls;
        }

        private void WriteSharedObjectSymbolSource(string p_FilePath, SharedObjectLibrary p_Library, string p_ModuleName, SharedObjectSymbol p_Symbol)
        {
            using TextWriter s_Writer = new StreamWriter(p_FilePath);

            s_Writer.WriteLine("/*");
            s_Writer.WriteLine(" *");
            s_Writer.WriteLine($" *\t\\brief {p_Library.Brief}");
            s_Writer.WriteLine();
            s_Writer.WriteLine();
            s_Writer.WriteLine($" *\t{p_Library.Description}");
            s_Writer.WriteLine("*/");

            // Write the autogenerated header
            WriteAutogeneratedHeader(s_Writer, p_Library.SemVer);

            s_Writer.WriteLine("# Use Intel syntax");
            s_Writer.WriteLine(".intel_syntax noprefix");
            s_Writer.WriteLine();

            // Write File Information
            s_Writer.WriteLine($".section .openorbis.finfo.{p_ModuleName},\"ax\",%progbits");
            s_Writer.WriteLine(".align 4");

            // Write Stubs information
            s_Writer.WriteLine("# Set the section that will be used later.");
            s_Writer.WriteLine($".section .openorbis.fstubs.{p_Library.Name},\"ax\",%progbits");
            s_Writer.WriteLine(".align 4");
            s_Writer.WriteLine();

            /*
                .section .openorbis.fstubs.$$LIB_NAME$$,"ax",%progbits
                    .align 4
                .global $$FUNCTION_NAME$$
                .type $$FUNCTION_NAME$$, %function
                $$FUNCTION_NAME$$:
                    .string "$$NID$$"
                    .align 4
            */

            // Do a class match, since the type flag may not be updated
            switch (p_Symbol)
            {
                // Handle functions
                case SharedObjectSymbolFunction s_Function:
                    s_Writer.WriteLine($".global {s_Function.Name}");

                    // https://sourceware.org/binutils/docs/as/Type.html#Type
                    s_Writer.WriteLine($".type {s_Function.Name}, %function");
                    s_Writer.WriteLine($"{s_Function.Name}:");
                    s_Writer.WriteLine($"\t.string \"{s_Function.EncodedId}\" ");

                    // TODO: Determine if this is needed
                    s_Writer.WriteLine(".align 4");

                    s_Writer.WriteLine();
                    break;

                // Handle data
                case SharedObjectSymbolData s_Data:
                    s_Writer.WriteLine($".global {s_Data.Name}");

                    // https://sourceware.org/binutils/docs/as/Type.html#Type
                    s_Writer.WriteLine($".type {s_Data.Name}, %object");

                    // TODO: Determine if we are referencing this the same way as functions
                    // or do we need to figure out the assembly equiv of it
                    // uint8_t .byte
                    // uint32_t .dword
                    // uint64_t .quad
                    // etc, or do we just leave this as-is. I currently am unsure

                    // TODO: Ask spec, cv, sleirs, flatz, chendo

                    s_Writer.WriteLine($"{s_Data.Name}:");
                    s_Writer.WriteLine($"\t.string \"{s_Data.EncodedId}\" ");

                    // TODO: Determine if this is needed
                    s_Writer.WriteLine(".align 4");

                    s_Writer.WriteLine();
                    break;

                // Handle structs/unions/enums
                case SharedObjectSymbolStruct s_Struct:
                    s_Writer.WriteLine($".global {s_Struct.Name}");

                    // https://sourceware.org/binutils/docs/as/Type.html#Type
                    s_Writer.WriteLine($".type {s_Struct.Name}, %object");
                    s_Writer.WriteLine($"{s_Struct.Name}:");
                    s_Writer.WriteLine($"\t.string \"{s_Struct.EncodedId}\" ");

                    // TODO: Determine if this is needed for structs
                    s_Writer.WriteLine(".align 4");

                    s_Writer.WriteLine();
                    break;

                // Handle TLS symbols
                case SharedObjectSymbolTls s_Tls:
                    s_Writer.WriteLine($".global {s_Tls.Name}");

                    // https://sourceware.org/binutils/docs/as/Type.html#Type
                    s_Writer.WriteLine($".type {s_Tls.Name}, %tls_object");
                    s_Writer.WriteLine($"{s_Tls.Name}:");
                    s_Writer.WriteLine($"\t.string \"{s_Tls.EncodedId}\" ");

                    // TODO: Determine if this is needed for TLS
                    s_Writer.WriteLine(".align 4");

                    s_Writer.WriteLine();
                    break;
            }
        }

        /// <summary>
        /// Compiles every stub symbol .S file generated for a module in one clang invocation.
        ///
        /// The file list is passed via an @-response-file rather than directly on the command
        /// line: a module like libc now generates thousands of per-symbol .S files, and a flat
        /// argument string/list of that size risks exceeding Windows' ~32767-char command-line
        /// limit. clang is given no -o, so (confirmed empirically) it writes one .o per input
        /// file, named from each input's basename, into the process's working directory - so the
        /// working directory is set to the module's output directory and each resulting .o is
        /// renamed to .so to keep the existing extension convention.
        /// </summary>
        private bool CompileSharedObjectModuleStubs(string p_ModuleOutputPath, List<string> p_StubSourcePaths)
        {
            string? s_ResponseFilePath = null;

            try
            {
                s_ResponseFilePath = Path.Combine(p_ModuleOutputPath, ".compile_stubs.rsp");
                File.WriteAllLines(s_ResponseFilePath, p_StubSourcePaths.Select(p_Path => $"\"{p_Path}\""));

                var s_ClangCompileInfo = new ProcessStartInfo()
                {
                    FileName = "clang",
                    WorkingDirectory = p_ModuleOutputPath,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };

                s_ClangCompileInfo.ArgumentList.Add("--target=x86_64-pc-freebsd12-elf");
                s_ClangCompileInfo.ArgumentList.Add("-shared");
                s_ClangCompileInfo.ArgumentList.Add("-ffreestanding");
                s_ClangCompileInfo.ArgumentList.Add("-nostdlib");
                s_ClangCompileInfo.ArgumentList.Add("-fno-builtin");
                s_ClangCompileInfo.ArgumentList.Add("-fPIC");
                s_ClangCompileInfo.ArgumentList.Add("-c");
                s_ClangCompileInfo.ArgumentList.Add($"@{s_ResponseFilePath}");

                // Start the process
                using var s_ClangProcess = Process.Start(s_ClangCompileInfo);

                // Validate process was created
                if (s_ClangProcess is null)
                    return false;

                // Wait for the process to close
                var s_CompilerOutput = s_ClangProcess.StandardOutput.ReadToEnd();
                var s_CompilerError = s_ClangProcess.StandardError.ReadToEnd();
                s_ClangProcess.WaitForExit();

                // Check the return code
                if (s_ClangProcess.ExitCode != 0)
                {
                    Console.WriteLine($"Compiling failed:\r\n\tOutput: ({s_CompilerOutput})\r\n\tError: ({s_CompilerError}).");
                    return false;
                }

                // clang wrote one .o per input, named from each input's basename, into
                // p_ModuleOutputPath (its working directory) - rename each to .so
                foreach (var l_SourcePath in p_StubSourcePaths)
                {
                    var s_ObjectPath = Path.ChangeExtension(l_SourcePath, ".o");
                    var s_StubObjectPath = Path.ChangeExtension(l_SourcePath, ".so");

                    if (File.Exists(s_ObjectPath))
                        File.Move(s_ObjectPath, s_StubObjectPath, overwrite: true);
                }
            }
            catch (Exception p_Exception)
            {
                Console.WriteLine($"Error compiling stubs in ({p_ModuleOutputPath}) ex: ({p_Exception.Message}).");
                return false;
            }
            finally
            {
                if (s_ResponseFilePath is not null && File.Exists(s_ResponseFilePath))
                    File.Delete(s_ResponseFilePath);
            }

            return true;
        }

        private bool ArchiveSharedObjects()
        {
            // Check if llvm-ar is installed on sys
            if(!Utils.CheckForLLVMar()){
                Console.WriteLine("llvm-ar in not installed on your system.");
                return false;
            }

            if (!Quiet)
                Console.WriteLine("Starting archival of stubs...");

            var s_Directories = Directory.GetDirectories(OutputPath);

            foreach (var l_DirectoryPath in s_Directories)
            {
                var s_StubObjectPaths = Directory.GetFiles(l_DirectoryPath).Where(p_FilePath => p_FilePath.EndsWith(".so")).ToList();

                if (s_StubObjectPaths.Count == 0)
                    continue;

                var s_ArchivePath = l_DirectoryPath + "_stub.a";
                string? s_ResponseFilePath = null;

                try
                {
                    // Route the member list through an @-response-file instead of a flat argument
                    // string: a module directory can now hold thousands of per-symbol .so files
                    // (e.g. libc), and concatenating that many paths into one command line risks
                    // exceeding Windows' ~32767-char command-line limit.
                    s_ResponseFilePath = Path.Combine(l_DirectoryPath, ".archive_stubs.rsp");
                    File.WriteAllLines(s_ResponseFilePath, s_StubObjectPaths.Select(p_Path => $"\"{p_Path}\""));

                    // Create new process creation information
                    var s_ArProcessInfo = new ProcessStartInfo()
                    {
                        FileName = "llvm-ar",
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    };

                    s_ArProcessInfo.ArgumentList.Add("rcs");
                    s_ArProcessInfo.ArgumentList.Add(s_ArchivePath);
                    s_ArProcessInfo.ArgumentList.Add($"@{s_ResponseFilePath}");

                    // Start the process
                    using var s_ArProcess = Process.Start(s_ArProcessInfo);

                    // Validate process was created
                    if (s_ArProcess is null)
                        return false;

                    // Wait for the process to close
                    var s_ArchiverOutput = s_ArProcess.StandardOutput.ReadToEnd();
                    var s_ArchiverError = s_ArProcess.StandardError.ReadToEnd();
                    s_ArProcess.WaitForExit();

                    // Check the return code
                    if (s_ArProcess.ExitCode != 0)
                    {
                        Console.WriteLine($"Archiving failed:\r\n\tOutput: ({s_ArchiverOutput})\r\n\tError: ({s_ArchiverError}).");
                        return false;
                    }

                }
                catch (Exception p_Exception)
                {
                    Console.WriteLine($"Error Archiving ({s_ArchivePath}) ex: ({p_Exception.Message}).");
                    return false;
                }
                finally
                {
                    if (s_ResponseFilePath is not null && File.Exists(s_ResponseFilePath))
                        File.Delete(s_ResponseFilePath);
                }
            }
            return true;
        }

        private string GetNormalizedPath(string p_OutputPath, string p_SharedObjectName)
        {
            return Path.Combine(p_OutputPath, p_SharedObjectName.ToLower().Replace(".sprx", string.Empty).Replace(".prx", string.Empty).Replace(".sdll", string.Empty).Replace(".dll", string.Empty)).Replace("\\", "/");
        }

        private string GetStubPath(string p_OutputPath, string p_LibraryName, string p_SymbolName)
        {
            return GetNormalizedPath(p_OutputPath, $"{p_LibraryName}.{p_SymbolName}") + ".S";
        }

        public string GetStubObjectPath(string p_OutputPath, string p_LibraryName, string p_SymbolName)
        {
            return GetNormalizedPath(p_OutputPath, $"{p_LibraryName}.{p_SymbolName}") + ".so";
        }

        private void WriteAutogeneratedHeader(TextWriter p_Writer, SemanticVersion p_Version)
        {
            p_Writer.WriteLine("/* ------------------------------------------------------------------------------ ");
            p_Writer.WriteLine(" * <auto-generated> ");
            p_Writer.WriteLine(" *     This code was generated by a tool (stubtool).");
            p_Writer.WriteLine(" *");
            p_Writer.WriteLine(" *     Changes to this file may cause incorrect behavior and will be lost if");
            p_Writer.WriteLine(" *     the code is regenerated.");
            p_Writer.WriteLine($" * VERSION: {p_Version}");
            p_Writer.WriteLine(" * </auto-generated>");
            p_Writer.WriteLine(" * ------------------------------------------------------------------------------ */");
            p_Writer.WriteLine();
            p_Writer.WriteLine();

        }
    }
}
