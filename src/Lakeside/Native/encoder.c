// The LCD scene is always an opaque 480 x 480 RGBA canvas at the encoder.
// Keep Skia's quantization, chroma sampling and colour profile. Standard
// Huffman codes remove its second statistical pass without changing the image.
#include <node_api.h>
#include <turbojpeg.h>

static napi_value encode(napi_env env, napi_callback_info info) {
    napi_value argv[3], result;
    size_t n = 3, pixels = 0, profileLen = 0, length = 0;
    void *rgba = NULL, *profile = NULL;
    unsigned char *jpeg = NULL;
    int flags = 0;
    if (napi_get_cb_info(env, info, &n, argv, NULL, NULL) != napi_ok || n < 2 ||
        napi_get_buffer_info(env, argv[0], &rgba, &pixels) != napi_ok || !rgba || pixels != 480*480*4 ||
        napi_get_buffer_info(env, argv[1], &profile, &profileLen) != napi_ok || !profile || profileLen > 16384 ||
        (n == 3 && napi_get_value_int32(env, argv[2], &flags) != napi_ok)) {
        napi_throw_error(env, NULL, "Invalid frame or profile.");
        return NULL;
    }
    tjhandle codec = tj3Init(TJINIT_COMPRESS);
    if (!codec ||
        tj3Set(codec, TJPARAM_SUBSAMP, TJSAMP_420) ||
        tj3Set(codec, TJPARAM_QUALITY, 83) ||
        tj3Set(codec, TJPARAM_OPTIMIZE, flags & 1) ||
        tj3Set(codec, TJPARAM_FASTDCT, (flags >> 1) & 1) ||
        tj3SetICCProfile(codec, profile, profileLen) ||
        tj3Compress8(codec, rgba, 480, 0, 480, TJPF_RGBX, &jpeg, &length) ||
        napi_create_buffer_copy(env, length, jpeg, NULL, &result) != napi_ok) {
        napi_throw_error(env, NULL, "Lakeside JPEG compression failed.");
        result = NULL;
    }
    if (jpeg) tj3Free(jpeg);
    if (codec) tj3Destroy(codec);
    return result;
}

NAPI_MODULE_INIT() {
    napi_value function;
    if (napi_create_function(env, "encode", NAPI_AUTO_LENGTH, encode, NULL, &function) != napi_ok) return NULL;
    return function;
}
