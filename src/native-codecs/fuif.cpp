// SPDX-License-Identifier: GPL-3.0-or-later
#include "worker.hpp"
#include "encoding/encoding.h"

static bool read_var(const Bytes& bytes, size_t& offset, uint32_t& value) {
    value = 0;
    for (int i = 0; i < 4 && offset < bytes.size(); ++i) {
        uint8_t v = bytes[offset++];
        value = (value << 7) | (v & 127);
        if (!(v & 128)) return true;
    }
    return false;
}

static bool decode_fuif(const Bytes& in) {
    if (in.size() < 12 || memcmp(in.data(), "FUIF", 4) != 0) return false;
    size_t pos = 4;
    uint32_t channels, depth, w, h, color, properties;
    if (!read_var(in, pos, channels) || !read_var(in, pos, depth) || !read_var(in, pos, w) ||
        !read_var(in, pos, h) || !read_var(in, pos, color) || !read_var(in, pos, properties) ||
        channels < '1' || channels > '4' || depth < '&' + 1 || depth > '&' + 16 ||
        !dimensions(int64_t(w) + 1, int64_t(h) + 1) || (color & 48) || properties > 128) return false;
    ++w; ++h;
    BlobReader stream(in.data(), in.size());
    Image image;
    if (!fuif_decode(stream, image) || image.error) return false;
    image.undo_transforms();
    const size_t count = channels - '0';
    if (image.error || image.channel.size() != count || image.w != int(w) || image.h != int(h) ||
        image.maxval < 1 || image.maxval > 65535) return false;
    for (const auto& plane : image.channel)
        if (plane.w != int(w) || plane.h != int(h)) return false;
    if (!header(w, h)) return false;
    Bytes row(w * 4);
    const auto scale = [&](size_t c, int y, int x) {
        const int value = std::clamp<int>(image.channel[c].value(y, x), 0, image.maxval);
        return uint8_t((value * 255 + image.maxval / 2) / image.maxval);
    };
    for (uint32_t y = 0; y < h; ++y) {
        for (uint32_t x = 0; x < w; ++x) {
            const size_t p = x * 4;
            for (size_t c = 0; c < 3; ++c) row[p + c] = scale(count < 3 ? 0 : c, y, x);
            row[p + 3] = count == 2 || count == 4 ? scale(count - 1, y, x) : 255;
        }
        if (!emit(row.data(), row.size())) return false;
    }
    return true;
}

static bool encode_fuif(const Bytes& in) {
    uint32_t w, h;
    if (!frame(in, w, h)) return false;
    Image image(w, h, 255, 4);
    for (uint32_t y = 0; y < h; ++y)
        for (uint32_t x = 0; x < w; ++x)
            for (int c = 0; c < 4; ++c)
                image.channel[c].value(y, x) = in[8 + (size_t(y) * w + x) * 4 + c];
    image.recompute_minmax();
    auto options = default_fuif_options;
    BlobIO output;
    if (!fuif_encode(output, image, options)) return false;
    size_t size = 0;
    std::unique_ptr<uint8_t[]> bytes(output.release(&size));
    return size > 0 && size <= MaxEncoded && emit(bytes.get(), size);
}

bool fuif(const Bytes& in, bool encode) {
    redirect_stdout_to_stderr();
    return encode ? encode_fuif(in) : decode_fuif(in);
}
