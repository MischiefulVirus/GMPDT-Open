// SPDX-License-Identifier: GPL-3.0-or-later
#include "worker.hpp"
extern "C" {
#include "libbpg.h"
#include "flif.h"
}
#include "openjpeg.h"

bool bpg(const Bytes& bytes) {
    BPGImageInfo info{};
    if (bpg_decoder_get_info_from_buf(&info, nullptr, bytes.data(), int(bytes.size())) < 0 ||
        !dimensions(info.width, info.height)) return false;
    resource<BPGDecoderContext, bpg_decoder_close> decoder(bpg_decoder_open(), bpg_decoder_close);
    if (!decoder || bpg_decoder_decode(decoder.get(), bytes.data(), int(bytes.size())) < 0 ||
        bpg_decoder_get_info(decoder.get(), &info) < 0 || !dimensions(info.width, info.height) ||
        bpg_decoder_start(decoder.get(), BPG_OUTPUT_FORMAT_RGBA32) < 0 || !header(info.width, info.height)) return false;
    Bytes row(info.width * 4);
    for (uint32_t y = 0; y < info.height; ++y)
        if (bpg_decoder_get_line(decoder.get(), row.data()) < 0 || !emit(row.data(), row.size())) return false;
    return true;
}

bool flif(const Bytes& in, bool encode) {
    if (encode) {
        uint32_t w, h;
        if (!frame(in, w, h)) return false;
        resource<FLIF_IMAGE, flif_destroy_image> image(flif_import_image_RGBA(w, h, in.data() + 8, w * 4), flif_destroy_image);
        resource<FLIF_ENCODER, flif_destroy_encoder> encoder(flif_create_encoder(), flif_destroy_encoder);
        if (!image || !encoder) return false;
        flif_encoder_set_alpha_zero_lossless(encoder.get());
        flif_encoder_add_image(encoder.get(), image.get());
        void* data = nullptr;
        size_t size = 0;
        const bool ok = flif_encoder_encode_memory(encoder.get(), &data, &size) > 0;
        const std::unique_ptr<void, decltype(&flif_free_memory)> buffer(data, flif_free_memory);
        return ok && size > 0 && size <= MaxEncoded && emit(data, size);
    }
    resource<FLIF_INFO, flif_destroy_info> info(flif_read_info_from_memory(in.data(), in.size()), flif_destroy_info);
    if (!info || flif_info_num_images(info.get()) != 1 ||
        !dimensions(flif_info_get_width(info.get()), flif_info_get_height(info.get()))) return false;
    resource<FLIF_DECODER, flif_destroy_decoder> decoder(flif_create_decoder(), flif_destroy_decoder);
    if (!decoder || flif_decoder_decode_memory(decoder.get(), in.data(), in.size()) <= 0) return false;
    FLIF_IMAGE* image = flif_decoder_get_image(decoder.get(), 0);
    if (!image) return false;
    const uint32_t w = flif_image_get_width(image), h = flif_image_get_height(image);
    if (!dimensions(w, h) || !header(w, h)) return false;
    Bytes row(w * 4);
    for (uint32_t y = 0; y < h; ++y) {
        flif_image_read_row_RGBA8(image, y, row.data(), row.size());
        if (!emit(row.data(), row.size())) return false;
    }
    return true;
}

struct MemoryInput { const Bytes& data; size_t position = 0; };

static OPJ_SIZE_T read_jph(void* out, OPJ_SIZE_T count, void* user) {
    auto& in = *static_cast<MemoryInput*>(user);
    count = std::min<size_t>(count, in.data.size() - in.position);
    if (count == 0) return OPJ_SIZE_T(-1);
    memcpy(out, in.data.data() + in.position, count);
    in.position += count;
    return count;
}
static OPJ_BOOL seek_jph(OPJ_OFF_T where, void* user) {
    auto& in = *static_cast<MemoryInput*>(user);
    if (where < 0 || uint64_t(where) > in.data.size()) return OPJ_FALSE;
    in.position = size_t(where);
    return OPJ_TRUE;
}
static OPJ_OFF_T skip_jph(OPJ_OFF_T delta, void* user) {
    auto& in = *static_cast<MemoryInput*>(user);
    if (delta < -OPJ_OFF_T(in.position) || delta > OPJ_OFF_T(in.data.size() - in.position)) return -1;
    in.position = size_t(OPJ_OFF_T(in.position) + delta);
    return delta;
}

bool jph(const Bytes& bytes) {
    static const uint8_t jp2_magic[] = {0,0,0,12,'j','P',' ',' ',13,10,135,10};
    const bool container = bytes.size() >= sizeof(jp2_magic) &&
        memcmp(bytes.data(), jp2_magic, sizeof(jp2_magic)) == 0;
    if (!container && (bytes.size() < 4 || bytes[0] != 255 || bytes[1] != 79)) return false;
    MemoryInput input{bytes};
    resource<opj_stream_t, opj_stream_destroy> stream(opj_stream_create(65536, OPJ_TRUE), opj_stream_destroy);
    resource<opj_codec_t, opj_destroy_codec> codec(opj_create_decompress(container ? OPJ_CODEC_JP2 : OPJ_CODEC_J2K), opj_destroy_codec);
    if (!stream || !codec) return false;
    opj_stream_set_user_data(stream.get(), &input, nullptr);
    opj_stream_set_user_data_length(stream.get(), bytes.size());
    opj_stream_set_read_function(stream.get(), read_jph);
    opj_stream_set_seek_function(stream.get(), seek_jph);
    opj_stream_set_skip_function(stream.get(), skip_jph);
    opj_dparameters_t params{};
    opj_set_default_decoder_parameters(&params);
    opj_image_t* raw = nullptr;
    if (!opj_setup_decoder(codec.get(), &params) || !opj_read_header(stream.get(), codec.get(), &raw)) return false;
    resource<opj_image_t, opj_image_destroy> image(raw, opj_image_destroy);
    const int64_t w = int64_t(image->x1) - image->x0, h = int64_t(image->y1) - image->y0;
    const uint32_t count = image->numcomps;
    if (!dimensions(w, h) || (count != 1 && count != 3 && count != 4)) return false;
    for (uint32_t c = 0; c < count; ++c) {
        const auto& p = image->comps[c];
        if (p.w != w || p.h != h || p.prec < 1 || p.prec > 16 || p.dx != 1 || p.dy != 1) return false;
    }
    if (!opj_decode(codec.get(), stream.get(), image.get()) || !opj_end_decompress(codec.get(), stream.get()) ||
        image->numcomps != count || (image->color_space != OPJ_CLRSPC_SRGB &&
         image->color_space != OPJ_CLRSPC_GRAY && image->color_space != OPJ_CLRSPC_UNSPECIFIED &&
         image->color_space != OPJ_CLRSPC_UNKNOWN)) return false;
    for (uint32_t c = 0; c < count; ++c) {
        const auto& p = image->comps[c];
        if (!p.data || p.w != w || p.h != h || p.prec < 1 || p.prec > 16) return false;
    }
    if (count == 4 && !image->comps[3].alpha) return false;
    if (!header(w, h)) return false;
    const auto to_byte = [&](uint32_t c, size_t i) {
        const auto& p = image->comps[c];
        const int max = (1 << p.prec) - 1, bias = p.sgnd ? (1 << (p.prec - 1)) : 0;
        return uint8_t((std::clamp(p.data[i] + bias, 0, max) * 255 + max / 2) / max);
    };
    Bytes row(size_t(w) * 4);
    for (size_t y = 0; y < size_t(h); ++y) {
        for (size_t x = 0; x < size_t(w); ++x) {
            const size_t i = y * w + x;
            for (uint32_t c = 0; c < 3; ++c) row[4 * x + c] = to_byte(count == 1 ? 0 : c, i);
            row[4 * x + 3] = count == 4 ? to_byte(3, i) : 255;
        }
        if (!emit(row.data(), row.size())) return false;
    }
    return true;
}
