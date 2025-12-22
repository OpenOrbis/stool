using stubtool.Stubs;
using System.Management.Automation;
using System.Diagnostics;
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
                    - For loop to go trought p_Objects???
                        - Create .so with clang (process class) in p_OutputPath
            */

            if(!Utils.CheckForClang())
            {
                Console.WriteLine($"[ERROR] Utils.CheckForClang() failed. Make sure clang is properly installed!");
                return false;
            }            

            // Log how many shared object stubs we are compliling
            if (!Quiet)
                Console.WriteLine($"Compiling ({SharedObjects.Count()}) shared object stubs...");
            
            // Iterate each of the shared objects
            foreach(SharedObjectModule s_SharedObject in SharedObjects)
            {
                // Generate the shared object stub
                if (!GenereateSharedObjectModule(s_SharedObject))
                {
                    Console.WriteLine($"Could not generate and compile {s_SharedObject.Name}.");
                    return false;
                }

                //if (s_SharedObject.Name != Path.GetFileNameWithoutExtension(s_SharedObject.FileName))
                //    continue;

                //// Compile the shared object stub
                //if(!CompileSharedObjectStub(s_SharedObject.Name))
                //{
                //    Console.WriteLine($"[ERROR] Issue compiling {s_SharedObject.Name}");
                //    return false;
                //}
            }

            if (!ArchiveSharedObjects())
            {
                Console.WriteLine("Could not archive shared object stubs.");
                return false;
            }

            return true;
            //throw new NotImplementedException();
        }

        /// <summary>
        /// Generates the stubs for a single shared object
        /// 
        /// This will iterate over all of the libraries, and generate subs for those exported libraries
        /// </summary>
        /// <param name="p_Module">SharedObjectModule</param>
        private bool GenereateSharedObjectModule(SharedObjectModule p_Module)
        {
            var s_SharedObjectModulePath = Path.Combine(OutputPath, p_Module.FileName);
            if (!Directory.Exists(s_SharedObjectModulePath))
                Directory.CreateDirectory(s_SharedObjectModulePath);

            // Iterate each library in the shared object
            foreach (var l_Library in p_Module.Libraries)
            {
                // Skip over any libraries that are not exported
                if (!l_Library.Exported)
                    continue;
                
                // Generate the stub for the library
                GenerateSharedObjectLibrarySource(s_SharedObjectModulePath, l_Library, p_Module.FileName);

                // Compile the stub
                if (!CompileSharedObjectLibraryStub(s_SharedObjectModulePath, l_Library))
                    return false;
            }

            return true;
        }

        private void GenerateSharedObjectLibrarySource(string p_OutputPath, SharedObjectLibrary p_Library, string p_ModuleName)
        {
            var s_FilePath = GetStubPath(p_OutputPath, p_Library.Name);

            using TextWriter s_Writer = new StreamWriter(s_FilePath);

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

            // Iterate through all symbols
            foreach (var s_Symbol in p_Library.Symbols)
            {
                // Do a class match, since the type flag may not be updated
                switch (s_Symbol)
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

                    // Handle unknown types
                    default:
                        if (!Quiet)
                            Console.WriteLine($"Unknown Symbol Type for ({s_Symbol.Name}, {s_Symbol.EncodedId}), skipping...");
                        break;
                }
            }
        }

        /*
            TODO:
                -> see why it spills for few files missing err
                -> silence clang output in final???
        */
        private bool CompileSharedObjectLibraryStub(string p_SharedModuleOutputPath, SharedObjectLibrary p_Library)
        {
            try
            {
                var s_StubPath = GetStubPath(p_SharedModuleOutputPath, p_Library.Name);
                var s_StubObjectPath = GetStubObjectPath(p_SharedModuleOutputPath, p_Library.Name);

                // Create new process creation information
                var s_ClangCompileInfo = new ProcessStartInfo()
                {
                    FileName = "clang",
                    Arguments = $"--target=x86_64-pc-freebsd12-elf -shared -ffreestanding -nostdlib -fno-builtin -fPIC -c \"{s_StubPath}\" -o \"{s_StubObjectPath}\"", // All flags good I guess???
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };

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
                if(s_ClangProcess.ExitCode != 0)
                {
                    Console.WriteLine($"Compiling failed:\r\n\tOutput: ({s_CompilerOutput})\r\n\tError: ({s_CompilerError}).");
                    return false;
                }
                
            }
            catch (Exception p_Exception)
            {
                Console.WriteLine($"Error compiling ({p_Library.Name}) ex: ({p_Exception.Message}).");
                return false;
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
                if (!Directory.GetFiles(l_DirectoryPath).Any(p_FilesPath => p_FilesPath.EndsWith(".so")))
                    continue;

                var s_ArchivePath = l_DirectoryPath + "_stub.a";

                try
                {
                    // Create new process creation information
                    var s_ArProcessInfo = new ProcessStartInfo()
                    {
                        FileName = "llvm-ar",
                        Arguments = $"rcs {s_ArchivePath} ", // All flags good I guess???
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    };

                    // Loop over dir and append to arguments 
                    foreach(string l_FilePath in Directory.GetFiles(l_DirectoryPath)){
                        if(l_FilePath.EndsWith(".so")){
                            s_ArProcessInfo.Arguments += $"{l_FilePath} ";
                        }
                    }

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
            }
            return true;
        }

        private string GetNormalizedPath(string p_OutputPath, string p_SharedObjectName)
        {
            return Path.Combine(p_OutputPath, p_SharedObjectName.ToLower().Replace(".sprx", string.Empty).Replace(".prx", string.Empty).Replace(".sdll", string.Empty).Replace(".dll", string.Empty)).Replace("\\", "/");
        }

        private string GetStubPath(string p_OutputPath, string p_SharedObjectName)
        {
            return GetNormalizedPath(p_OutputPath, p_SharedObjectName) + ".S";
        }

        public string GetStubObjectPath(string p_OutputPath, string p_SharedObjectName)
        {
            return GetNormalizedPath(p_OutputPath, p_SharedObjectName) + ".so";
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
