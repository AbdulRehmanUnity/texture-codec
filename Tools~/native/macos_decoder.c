#include <dav1d/dav1d.h>
#include <limits.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>

typedef struct
{
    Dav1dContext *context;
    Dav1dPicture picture;
    uint8_t *pixels;
} Decoder;

void sw_art_close(Decoder *decoder)
{
    if (!decoder)
    {
        return;
    }

    free(decoder->pixels);
    dav1d_picture_unref(&decoder->picture);
    dav1d_close(&decoder->context);
    free(decoder);
}

Decoder *sw_art_open(const uint8_t *ivf, int length)
{
    if (!ivf || length < 44 || memcmp(ivf, "DKIF", 4) || memcmp(ivf + 8, "AV01", 4))
    {
        return NULL;
    }

    unsigned header = ivf[6] | (unsigned)ivf[7] << 8;
    if (header < 32 || header > (unsigned)length - 12)
    {
        return NULL;
    }

    const uint8_t *frame = ivf + header;
    uint32_t size = frame[0] | (uint32_t)frame[1] << 8 |
                    (uint32_t)frame[2] << 16 | (uint32_t)frame[3] << 24;
    if (!size || size > (unsigned)length - header - 12)
    {
        return NULL;
    }

    Decoder *decoder = calloc(1, sizeof(*decoder));
    if (!decoder)
    {
        return NULL;
    }

    Dav1dSettings settings;
    dav1d_default_settings(&settings);
    settings.n_threads = 1;
    settings.max_frame_delay = 1;
    Dav1dData data = {0};
    if (dav1d_open(&decoder->context, &settings) < 0)
    {
        free(decoder);
        return NULL;
    }

    uint8_t *destination = dav1d_data_create(&data, size);
    if (!destination)
    {
        sw_art_close(decoder);
        return NULL;
    }

    memcpy(destination, frame + 12, size);
    int result = dav1d_send_data(decoder->context, &data);
    dav1d_data_unref(&data);
    if (result < 0 || dav1d_get_picture(decoder->context, &decoder->picture) < 0)
    {
        sw_art_close(decoder);
        return NULL;
    }

    return decoder;
}

int sw_art_next(Decoder *decoder, const uint8_t *alpha, int alpha_size,
                int canvas_width, int canvas_height, int width, int height, uint8_t **pixels)
{
    if (!decoder || !alpha || !pixels || width < 1 || height < 1 ||
        canvas_width < width || canvas_height < height ||
        (int64_t)canvas_width * canvas_height > alpha_size ||
        (int64_t)width * height * 4 > INT_MAX)
    {
        return -1;
    }

    Dav1dPicture *picture = &decoder->picture;
    if (picture->p.w != canvas_width || picture->p.h != canvas_height ||
        picture->p.layout != DAV1D_PIXEL_LAYOUT_I444 || picture->p.bpc != 8)
    {
        return -1;
    }

    int size = width * height * 4;
    uint8_t *output = realloc(decoder->pixels, size);
    if (!output)
    {
        return -1;
    }

    decoder->pixels = output;
    for (int y = 0; y < height; y++)
    {
        const uint8_t *red = (uint8_t *)picture->data[0] + y * picture->stride[0];
        const uint8_t *green = (uint8_t *)picture->data[1] + y * picture->stride[1];
        const uint8_t *blue = (uint8_t *)picture->data[2] + y * picture->stride[1];
        const uint8_t *alpha_row = alpha + y * canvas_width;
        uint8_t *row = output + (height - 1 - y) * width * 4;
        for (int x = 0; x < width; x++)
        {
            row[4 * x] = red[x];
            row[4 * x + 1] = green[x];
            row[4 * x + 2] = blue[x];
            row[4 * x + 3] = alpha_row[x];
        }
    }

    *pixels = output;
    return size;
}
