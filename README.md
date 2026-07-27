# stubtool

A PlayStation 4 (PS4) development tool for parsing system binaries and generating stub libraries for homebrew development. Part of the OpenOrbis ecosystem.

## Description

stubtool is a .NET 8.0 command-line application that helps PS4 homebrew developers by:
- Parsing PS4 system binaries (.sprx, .prx, .dll, .sdll) to extract symbol information
- Generating stub implementations of PS4 system libraries for linking homebrew applications
- Creating C/C++ header files from parsed library information
- Managing NIDs (Name IDs) and symbol resolution
- Supporting multiple PS4 firmware versions

## Prerequisites

- [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- `clang` (for compiling assembly stubs)
- `llvm-ar` or `ar` (for creating archives)
- [mise](https://mise.jdx.dev/) (optional, for automated environment setup)

## Compiling

```bash
# Clone the repository
git clone https://github.com/OpenOrbis/stool.git
cd stool

# Build the project
cd stubtool
dotnet build

# Build in Release mode
dotnet build -c Release

# Create a self-contained executable
dotnet publish -c Release -r linux-x64 --self-contained -o ../publish
```

## Usage

stubtool provides several commands for different tasks:

### Generate Stubs
Generate stub libraries from JSON data:

```bash
dotnet run -- generate-stubs -i input.json -o output_directory
```

### Parse Binaries
Extract symbol information from PS4 binaries:

```bash
dotnet run -- parse-binaries [options]
```

### Generate Headers
Create C/C++ header files:

```bash
dotnet run -- generate-headers [options]
```

### Other Commands
- `encode` - Encoding utilities
- `parse-libdoc` - Parse library documentation
- `update-json` - Update existing JSON files
- `update-header` - Update existing header files

All commands support the `-q, --quiet` option to suppress output except errors.

### Example Workflow
1. Parse PS4 system binaries to extract symbols
2. Generate JSON representation of libraries
3. Create stub implementations from JSON
4. Use generated stubs in your PS4 homebrew project

## Support

For issues, feature requests, or questions:
- Open an issue on [GitHub](https://github.com/OpenOrbis/stool/issues)
- Join the [OpenOrbis Discord](https://discord.gg/GQr8ydn) community discussions

## Authors
- kiwidog
- Roko191
- seuros
- Shiva9361

## Thanks to
- ChendoChap
- CrazyVoid
- astrelsky
- idc
- Dr. Yenyen
