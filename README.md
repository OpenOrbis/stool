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

- [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- `clang` (for compiling assembly stubs)
- `llvm-ar` or `ar` (for creating archives)
- [mise](https://mise.jdx.dev/) (optional, for automated environment setup)

## Compiling

### Using mise (Recommended for Linux)

```bash
# Clone the repository
git clone https://github.com/OpenOrbis/stool.git
cd stool

# Install mise if you haven't already
curl https://mise.run | sh

# Install dependencies and build
mise install
mise run build

# Build release version
mise run build-release

# Create self-contained Linux executable
mise run publish
```

### Manual compilation

```bash
# Clone the repository
git clone https://github.com/OpenOrbis/stool.git
cd stool

# Build the project
cd stubtool
dotnet build -p:DefineConstants="PSPRX_INCLUDED"

# Build in Release mode
dotnet build -c Release -p:DefineConstants="PSPRX_INCLUDED"

# Create a self-contained executable
dotnet publish -c Release -r linux-x64 --self-contained -p:DefineConstants="PSPRX_INCLUDED" -o ../publish
```

## Usage

stubtool provides several commands for different tasks:

### Generate Stubs
Generate stub libraries from JSON data:
```bash
# Using mise
mise run run generate-stubs -i input.json -o output_directory

# Without mise
dotnet run -- generate-stubs -i input.json -o output_directory
```

### Parse Binaries
Extract symbol information from PS4 binaries:
```bash
# Using mise
mise run run parse-binaries [options]

# Without mise
dotnet run -- parse-binaries [options]
```

### Generate Headers
Create C/C++ header files:
```bash
# Using mise
mise run run generate-headers [options]

# Without mise
dotnet run -- generate-headers [options]
```

### Other Commands
- `encode` - Encoding utilities
- `parse-libdoc` - Parse library documentation
- `update-json` - Update existing JSON files
- `update-header` - Update existing header files

All commands support the `-q, --quiet` option to suppress output except errors.

### Available mise tasks
```bash
mise tasks          # List all available tasks
mise run build      # Build the project
mise run clean      # Clean build artifacts
mise run publish    # Create Linux executable
```

### Example Workflow
1. Parse PS4 system binaries to extract symbols
2. Generate JSON representation of libraries
3. Create stub implementations from JSON
4. Use generated stubs in your PS4 homebrew project

## Support

For issues, feature requests, or questions:
- Open an issue on [GitHub](https://github.com/OpenOrbis/stool/issues)
- Join the OpenOrbis community discussions

## Authors
- kiwidog
- Roko191

## Thanks to
- ChendoChap
- CrazyVoid
- astrelsky
- idc
- Dr. Yenyen