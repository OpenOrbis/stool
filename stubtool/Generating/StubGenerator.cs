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
                        - For each exported library in the module, link that library's stub .S
                          files into its own real ET_DYN shared object (<library>_stub.so) in a
                          single clang invocation

                SLOP: this used to be "compile each .S to a relocatable .o (via clang -c), archive
                the module's .o's into <module>_stub.a" - kept below, commented out, for reference.
                Switched to actually linking a real shared object per library (dropping clang's -c)
                after prototyping proved the standard linker (lld) already does everything
                create-fself-cpp2 was otherwise reverse-engineering and hand-patching: linking a
                caller against a real .so with these stub symbols produces genuine `call sym@plt`
                sites (with real .plt/.got.plt and R_X86_64_JUMP_SLOT relocations, byte-identical
                to the PLT trampoline shape already confirmed against real Sony OELFs) and genuine
                GOT-indirect `mov` loads (with real R_X86_64_GLOB_DAT relocations) for object
                references - entirely for free, with no post-link binary patching needed. A static
                archive of real function bodies can never produce this: the linker only emits PLT/
                GOT indirection when a symbol resolves against an actual dynamic dependency, not a
                locally-linked-in archive member. This also makes the one-.S-per-symbol split
                (originally added to fix static-archive whole-member over-linking) no longer load-
                bearing - real dynamic symbol resolution only pulls in what's actually referenced
                regardless of file layout - but it's left as-is since it doesn't hurt anything.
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

            // SLOP: used to be `if (!ArchiveSharedObjects()) { ... }` here - each module's stub
            // .S files are now linked directly into a real <module>_stub.so by
            // CompileSharedObjectModuleStubs, so there's no separate archive-of-.o's step left to
            // run. ArchiveSharedObjects() is kept below, commented out, for reference.

            return true;
        }

        /// <summary>
        /// Generates and compiles the stubs for a single shared object (module)
        ///
        /// Every exported library's symbols are written out as one .S file per symbol, then each
        /// library's stub sources are linked into their own real shared object,
        /// &lt;library&gt;_stub.so - one .so per library, not per module. This isn't just an
        /// organizational choice: real module metadata (jsons/orbis455.json) genuinely declares
        /// the same C symbol name under multiple sibling libraries within one module (e.g.
        /// `sem_setname`/`sceKernelSetProcessProperty`/etc. exist under both `libkernel` and
        /// `libkernel_psmkit`) - confirmed the hard way, linking one .so per *module* instead hit
        /// real "multiple definition" errors from ld. Per-library granularity also matches the
        /// `.openorbis.fstubs.&lt;library&gt;` section naming this project already keys off of
        /// everywhere else, so a symbol's library attribution (and thus its NID, which can
        /// legitimately differ between sibling libraries) is preserved exactly rather than
        /// collapsed.
        /// </summary>
        /// <param name="p_Module">SharedObjectModule</param>
        private bool GenereateSharedObjectModule(SharedObjectModule p_Module)
        {
            var s_SharedObjectModulePath = Path.Combine(OutputPath, p_Module.FileName);
            if (!Directory.Exists(s_SharedObjectModulePath))
                Directory.CreateDirectory(s_SharedObjectModulePath);

            // Iterate each library in the shared object, writing one .S per stub symbol and
            // linking each library's sources into its own <library>_stub.so
            foreach (var l_Library in p_Module.Libraries)
            {
                // Skip over any libraries that are not exported
                if (!l_Library.Exported)
                    continue;

                var s_StubSourcePaths = GenerateSharedObjectLibrarySource(s_SharedObjectModulePath, l_Library, p_Module.FileName);
                if (s_StubSourcePaths.Count == 0)
                    continue;

                if (!CompileSharedObjectModuleStubs(s_SharedObjectModulePath, l_Library.Name, s_StubSourcePaths))
                    return false;
            }

            return true;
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
        /// Links every stub symbol .S file generated for a library directly into one real ET_DYN
        /// shared object, &lt;library&gt;_stub.so (inside the owning module's output directory),
        /// in a single clang invocation.
        ///
        /// The file list is passed via an @-response-file rather than directly on the command
        /// line: a library like libc now generates thousands of per-symbol .S files, and a flat
        /// argument string/list of that size risks exceeding Windows' ~32767-char command-line
        /// limit. Unlike the old -c (compile-only) approach, clang is given -shared -o directly,
        /// so it assembles every input and links them into the final shared object itself - no
        /// separate archive step needed.
        /// </summary>
        private bool CompileSharedObjectModuleStubs(string p_ModuleOutputPath, string p_LibraryName, List<string> p_StubSourcePaths)
        {
            string? s_ResponseFilePath = null;

            try
            {
                var s_OutputSharedObjectPath = Path.Combine(p_ModuleOutputPath, $"{p_LibraryName}_stub.so");
                var s_SoName = $"{p_LibraryName}_stub.so";

                s_ResponseFilePath = Path.Combine(p_ModuleOutputPath, $".link_stubs.{p_LibraryName}.rsp");
                File.WriteAllLines(s_ResponseFilePath, p_StubSourcePaths.Select(p_Path => $"\"{p_Path}\""));

                var s_ClangLinkInfo = new ProcessStartInfo()
                {
                    FileName = "clang",
                    WorkingDirectory = p_ModuleOutputPath,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };

                s_ClangLinkInfo.ArgumentList.Add("--target=x86_64-pc-freebsd12-elf");
                s_ClangLinkInfo.ArgumentList.Add("-shared");
                s_ClangLinkInfo.ArgumentList.Add("-ffreestanding");
                s_ClangLinkInfo.ArgumentList.Add("-nostdlib");
                s_ClangLinkInfo.ArgumentList.Add("-fno-builtin");
                s_ClangLinkInfo.ArgumentList.Add("-fPIC");
                s_ClangLinkInfo.ArgumentList.Add($"-Wl,-soname,{s_SoName}");
                s_ClangLinkInfo.ArgumentList.Add("-o");
                s_ClangLinkInfo.ArgumentList.Add(s_OutputSharedObjectPath);
                s_ClangLinkInfo.ArgumentList.Add($"@{s_ResponseFilePath}");

                // Start the process
                using var s_ClangProcess = Process.Start(s_ClangLinkInfo);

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
                    Console.WriteLine($"Linking failed:\r\n\tOutput: ({s_CompilerOutput})\r\n\tError: ({s_CompilerError}).");
                    return false;
                }
            }
            catch (Exception p_Exception)
            {
                Console.WriteLine($"Error linking stubs in ({p_ModuleOutputPath}) ex: ({p_Exception.Message}).");
                return false;
            }
            finally
            {
                if (s_ResponseFilePath is not null && File.Exists(s_ResponseFilePath))
                    File.Delete(s_ResponseFilePath);
            }

            return true;
        }

        // SLOP: original static-archive implementation, kept for reference (see the comment in
        // Generate() above for why this was replaced). Not called from anywhere anymore.
        /*
        private bool CompileSharedObjectModuleStubs_Original(string p_ModuleOutputPath, List<string> p_StubSourcePaths)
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
        */

        private string GetNormalizedPath(string p_OutputPath, string p_SharedObjectName)
        {
            return Path.Combine(p_OutputPath, p_SharedObjectName.ToLower().Replace(".sprx", string.Empty).Replace(".prx", string.Empty).Replace(".sdll", string.Empty).Replace(".dll", string.Empty)).Replace("\\", "/");
        }

        // SLOP: these used to route through GetNormalizedPath (which lowercases), same as module/
        // library directory names do for their own .prx/.sprx suffix-stripping. That's wrong for
        // per-symbol filenames specifically: real SDK metadata has symbol pairs that differ only
        // by case (e.g. WKBundleNodeHandleGetHTMLInputElementAutoFilled vs. ...Autofilled,
        // WKURLResponseCopyMIMEType vs. ...MimeType, both genuinely distinct, both need their own
        // NID) - lowercasing collapsed both onto the same file path, silently overwriting one with
        // the other. The old static-archive pipeline never errored on this (a duplicate archive
        // member is harmless), so one of each pair was silently dropped with no diagnostic; linking
        // per-library into a real .so turned it into a loud "multiple definition" error instead,
        // which is how this was actually found. Fixed by preserving exact case for per-symbol
        // paths (the .prx/.sprx stripping GetNormalizedPath does was never relevant to symbol
        // names in the first place).
        private string GetStubPath(string p_OutputPath, string p_LibraryName, string p_SymbolName)
        {
            return Path.Combine(p_OutputPath, $"{p_LibraryName}.{p_SymbolName}.S").Replace("\\", "/");
        }

        public string GetStubObjectPath(string p_OutputPath, string p_LibraryName, string p_SymbolName)
        {
            return Path.Combine(p_OutputPath, $"{p_LibraryName}.{p_SymbolName}.so").Replace("\\", "/");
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
