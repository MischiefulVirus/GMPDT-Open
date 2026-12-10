// SPDX-License-Identifier: GPL-3.0-or-later
#include "worker.hpp"
#include <libheif/heif.h>

#ifdef _WIN32
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#else
#include <dlfcn.h>
#endif

namespace {
class Module {
#ifdef _WIN32
    HMODULE handle = LoadLibraryExW(L"heif.dll", nullptr, LOAD_LIBRARY_SEARCH_APPLICATION_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
public:
    ~Module() { if (handle) FreeLibrary(handle); }
    template<class T> T load(const char* name) { return handle ? reinterpret_cast<T>(GetProcAddress(handle, name)) : nullptr; }
#else
    void* handle = dlopen("./libheif.so", RTLD_NOW | RTLD_LOCAL);
public:
    ~Module() { if (handle) dlclose(handle); }
    template<class T> T load(const char* name) { return handle ? reinterpret_cast<T>(dlsym(handle, name)) : nullptr; }
#endif
};
}

bool heif(const Bytes& bytes, bool avif) {
    Module module;
#define IMPORT(f) const auto f = module.load<decltype(&::f)>(#f); if (!f) return false;
    IMPORT(heif_get_file_mime_type)
    IMPORT(heif_context_alloc)
    IMPORT(heif_context_free)
    IMPORT(heif_context_set_maximum_image_size_limit)
    IMPORT(heif_context_read_from_memory_without_copy)
    IMPORT(heif_context_get_primary_image_handle)
    IMPORT(heif_image_handle_release)
    IMPORT(heif_image_handle_get_width)
    IMPORT(heif_image_handle_get_height)
    IMPORT(heif_decoding_options_alloc)
    IMPORT(heif_decoding_options_free)
    IMPORT(heif_decode_image)
    IMPORT(heif_image_release)
    IMPORT(heif_image_get_width)
    IMPORT(heif_image_get_height)
    IMPORT(heif_image_get_plane_readonly2)
#undef IMPORT
    const char* mime = heif_get_file_mime_type(bytes.data(), int(bytes.size()));
    if (!mime || (avif ? strcmp(mime, "image/avif") != 0 : strcmp(mime, "image/heic") != 0)) return false;
    const std::unique_ptr<heif_context, decltype(heif_context_free)> context(heif_context_alloc(), heif_context_free);
    if (!context) return false;
    heif_context_set_maximum_image_size_limit(context.get(), 16384);
    if (heif_context_read_from_memory_without_copy(context.get(), bytes.data(), bytes.size(), nullptr).code) return false;
    heif_image_handle* raw = nullptr;
    if (heif_context_get_primary_image_handle(context.get(), &raw).code || !raw) return false;
    const std::unique_ptr<heif_image_handle, decltype(heif_image_handle_release)> handle(raw, heif_image_handle_release);
    if (!dimensions(heif_image_handle_get_width(handle.get()), heif_image_handle_get_height(handle.get()))) return false;
    const std::unique_ptr<heif_decoding_options, decltype(heif_decoding_options_free)>
        options(heif_decoding_options_alloc(), heif_decoding_options_free);
    if (!options) return false;
    options->convert_hdr_to_8bit = 1;
    options->strict_decoding = 1;
    heif_image* image_raw = nullptr;
    if (heif_decode_image(handle.get(), &image_raw, heif_colorspace_RGB, heif_chroma_interleaved_RGBA, options.get()).code ||
        !image_raw) return false;
    const std::unique_ptr<heif_image, decltype(heif_image_release)> image(image_raw, heif_image_release);
    size_t stride = 0;
    const uint8_t* plane = heif_image_get_plane_readonly2(image.get(), heif_channel_interleaved, &stride);
    const int w = heif_image_get_width(image.get(), heif_channel_interleaved);
    const int h = heif_image_get_height(image.get(), heif_channel_interleaved);
    if (!plane || !dimensions(w, h) || stride < size_t(w) * 4 || !header(w, h)) return false;
    for (int y = 0; y < h; ++y)
        if (!emit(plane + size_t(y) * stride, size_t(w) * 4)) return false;
    return true;
}
