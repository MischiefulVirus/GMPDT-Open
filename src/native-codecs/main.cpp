// SPDX-License-Identifier: GPL-3.0-or-later
#include "worker.hpp"
#ifdef _WIN32
#include <fcntl.h>
#include <io.h>
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#else
#include <sys/resource.h>
#endif

#ifdef GMPDT_FUIF
bool fuif(const Bytes&, bool encode);
#else
bool bpg(const Bytes&);
bool flif(const Bytes&, bool encode);
bool jph(const Bytes&);
bool heif(const Bytes&, bool avif);
#endif

int main(int argc, char** argv) {
    if (argc != 3) return 2;
    const bool encode = std::string_view(argv[1]) == "encode";
    if (!encode && std::string_view(argv[1]) != "decode") return 2;
    const std::string_view id = argv[2];
#ifndef _WIN32
    // The worker only needs stdin/stdout and its installed libraries.
    const rlimit address_space {768ULL * 1024 * 1024, 768ULL * 1024 * 1024};
    const rlimit no_core {0, 0};
    if (setrlimit(RLIMIT_AS, &address_space) != 0 || setrlimit(RLIMIT_CORE, &no_core) != 0) return 2;
#else
    SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX | SEM_NOOPENFILEERRORBOX);
    std::unique_ptr<void, decltype(&CloseHandle)> job(CreateJobObjectW(nullptr, nullptr), CloseHandle);
    JOBOBJECT_EXTENDED_LIMIT_INFORMATION limits{};
    limits.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_PROCESS_MEMORY;
    limits.ProcessMemoryLimit = 768ULL * 1024 * 1024;
    if (!job || !SetInformationJobObject(job.get(), JobObjectExtendedLimitInformation, &limits, sizeof(limits)) ||
        !AssignProcessToJobObject(job.get(), GetCurrentProcess())) return 2;
    if (_setmode(_fileno(stdin), _O_BINARY) < 0 || _setmode(_fileno(stdout), _O_BINARY) < 0) return 2;
#endif
    try {
        const size_t limit = encode ? 8 + 4 * MaxPixels : MaxEncoded;
        Bytes input;
        std::array<uint8_t, 65536> chunk;
        while (size_t count = fread(chunk.data(), 1, chunk.size(), stdin)) {
            if (count > limit - input.size()) return 2;
            input.insert(input.end(), chunk.begin(), chunk.begin() + count);
        }
        if (ferror(stdin) || input.empty()) return 2;
        bool ok = false;
#ifdef GMPDT_FUIF
        if (id == "fuif") ok = fuif(input, encode);
#else
        if (id == "flif") ok = flif(input, encode);
        else if (!encode && id == "bpg") ok = bpg(input);
        else if (!encode && id == "jph") ok = jph(input);
        else if (!encode && (id == "heic" || id == "avif")) ok = heif(input, id == "avif");
#endif
        return ok && fflush(stdout) == 0 ? 0 : 1;
    } catch (...) {
        return 1;
    }
}
