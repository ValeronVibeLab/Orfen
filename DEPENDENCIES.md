# Build dependencies

The self-contained Windows x64 build uses .NET SDK 10.0.401, .NET Windows Desktop 10.0.12, NuGet packages pinned in the Public lock file, and llama.cpp build b13548. NuGet restore requires access to the configured package feeds or a populated local cache.

The runtime installer downloads the official [Windows CPU x64 archive](https://github.com/ggml-org/llama.cpp/releases/download/b13548/llama-b13548-bin-win-cpu-x64.zip), verifies its SHA-256 and copies only files listed in `Orfen/Packaging/PUBLIC-LLAMA.sha256`. Use `-ArchivePath` for an offline copy. The default destination is LocalAppData/Orfen/BuildDependencies; this directory has exactly the pinned 26-file Public runtime manifest.

The build script accepts that exact runtime directly. It also accepts a combined development dependency root: it checks the root's manifest and the SHA-256 of every pinned Public file, then creates a temporary isolated runtime containing only the pinned entries. Missing or modified files and unrelated roots fail with a diagnostic. No manual copying is needed and the source dependency root is not modified. To select a different root explicitly, pass `-DependencyRoot <path>`.

Archive SHA-256: `1513a0fd44d607b42828b6499f56ff6b3c7a94bd91770e8305c90d408f44cbc6`.

The native runtime requires the Microsoft Visual C++ 2015–2022 x64 Redistributable, installed separately. No LLM model is bundled. See the upstream llama.cpp license and LLVM OpenMP notice in the runtime and the notices in this tree.
