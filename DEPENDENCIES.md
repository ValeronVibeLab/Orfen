# Build dependencies

The self-contained Windows x64 build uses .NET SDK 10.0.401, .NET Windows Desktop 10.0.12, NuGet packages pinned in the Public lock file, and llama.cpp build b12211. NuGet restore requires access to the configured package feeds or a populated local cache.

The runtime installer downloads the official [Windows CPU x64 archive](https://github.com/ggml-org/llama.cpp/releases/download/b12211/llama-b12211-bin-win-cpu-x64.zip), verifies its SHA-256 and copies only files listed in `Orfen/Packaging/PUBLIC-LLAMA.sha256`. Use `-ArchivePath` for an offline copy. The default destination is LocalAppData/Orfen/BuildDependencies. Pass `-DependencyRoot` to the build script to use another directory.

Archive SHA-256: `23729000408c6968faf5e322afc99319d3b8c576ba872ef7663d9b89810090f3`.

The native runtime requires the Microsoft Visual C++ 2015–2022 x64 Redistributable, installed separately. No LLM model is bundled. See the upstream llama.cpp license and LLVM OpenMP notice in the runtime and the notices in this tree.
