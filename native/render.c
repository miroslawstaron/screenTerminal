#include "terminal.h"

#include <initguid.h>
#include <wincodec.h>
#include <limits.h>
#include <stdlib.h>

typedef struct {
    int source_start;
    int display_start;
    int show_at;
} Line;

struct Renderer {
    HDC buffer_dc;
    HBITMAP buffer;
    HGDIOBJ original_bitmap;
    int buffer_width;
    int buffer_height;
    HFONT terminal_font;
    UINT font_dpi;
    wchar_t *wrapped;
    Line *lines;
    int line_count;
    int line_height;
    int wrap_width;
    RECT viewport;
};

typedef struct {
    PAINTSTRUCT paint;
    HDC drawing;
    RECT area;
} Frame;

Renderer *create_renderer(void)
{
    return calloc(1, sizeof(Renderer));
}

void destroy_renderer(Renderer *renderer)
{
    if (renderer->buffer) {
        SelectObject(renderer->buffer_dc, renderer->original_bitmap);
        DeleteObject(renderer->buffer);
    }
    if (renderer->buffer_dc)
        DeleteDC(renderer->buffer_dc);
    if (renderer->terminal_font)
        DeleteObject(renderer->terminal_font);
    free(renderer->wrapped);
    free(renderer->lines);
    free(renderer);
}

static HDC prepare_buffer(Renderer *renderer, HDC target, int width, int height)
{
    if (!renderer->buffer_dc)
        renderer->buffer_dc = CreateCompatibleDC(target);
    if (!renderer->buffer_dc)
        return target;

    if (renderer->buffer_width != width || renderer->buffer_height != height) {
        HBITMAP bitmap = CreateCompatibleBitmap(target, width, height);
        if (!bitmap)
            return target;
        HGDIOBJ previous = SelectObject(renderer->buffer_dc, bitmap);
        if (renderer->buffer)
            DeleteObject(renderer->buffer);
        else
            renderer->original_bitmap = previous;
        renderer->buffer = bitmap;
        renderer->buffer_width = width;
        renderer->buffer_height = height;
    }
    return renderer->buffer_dc;
}

static bool begin_frame(HWND window, Renderer *renderer, Frame *frame, COLORREF color)
{
    HDC target = BeginPaint(window, &frame->paint);
    if (!target)
        return false;
    if (!GetClientRect(window, &frame->area) || frame->area.right <= 0 || frame->area.bottom <= 0) {
        EndPaint(window, &frame->paint);
        return false;
    }
    frame->drawing = prepare_buffer(renderer, target, frame->area.right, frame->area.bottom);
    FillRect(frame->drawing, &frame->paint.rcPaint, GetStockObject(BLACK_BRUSH));
    SetBkMode(frame->drawing, TRANSPARENT);
    SetTextColor(frame->drawing, color);
    return true;
}

static void end_frame(HWND window, Frame *frame)
{
    if (frame->drawing != frame->paint.hdc) {
        RECT clip = frame->paint.rcPaint;
        BitBlt(frame->paint.hdc, clip.left, clip.top, clip.right - clip.left, clip.bottom - clip.top,
               frame->drawing, clip.left, clip.top, SRCCOPY);
    }
    EndPaint(window, &frame->paint);
}

static HFONT make_font(int points, int dpi, int weight)
{
    return CreateFontW(-MulDiv(points, dpi, 72), 0, 0, 0, weight, FALSE, FALSE, FALSE, DEFAULT_CHARSET,
                       OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, ANTIALIASED_QUALITY, FIXED_PITCH | FF_MODERN, L"Consolas");
}

static bool wrap_source(Renderer *renderer, HDC dc, int width, const wchar_t *source, int length)
{
    SIZE cell;
    TEXTMETRICW metrics;
    if (!GetTextExtentPoint32W(dc, L"W", 1, &cell) || !GetTextMetricsW(dc, &metrics))
        return false;
    int columns = max(1, width / max(1, cell.cx));
    if (!renderer->wrapped)
        renderer->wrapped = malloc(((size_t)length * 2 + 1) * sizeof(*renderer->wrapped));
    if (!renderer->lines)
        renderer->lines = malloc(((size_t)length + 1) * sizeof(*renderer->lines));
    if (!renderer->wrapped || !renderer->lines)
        return false;

    int output = 0, column = 0, count = 0;
    renderer->lines[count++] = (Line){0, 0, 0};
    for (int i = 0; i < length; ++i) {
        wchar_t ch = source[i];
        if (ch == L'\n') {
            renderer->wrapped[output++] = L'\n';
            renderer->lines[count++] = (Line){i + 1, output, i + 1};
            column = 0;
        } else {
            if (column == columns) {
                renderer->wrapped[output++] = L'\n';
                renderer->lines[count++] = (Line){i, output, i + 1};
                column = 0;
            }
            renderer->wrapped[output++] = ch;
            ++column;
        }
    }
    renderer->wrapped[output] = L'\0';
    renderer->line_count = count;
    renderer->line_height = max(1, metrics.tmHeight);
    renderer->wrap_width = width;
    return true;
}

static int last_typed_line(const Renderer *renderer, int typed_length)
{
    int first = 0, limit = renderer->line_count;
    while (first + 1 < limit) {
        int middle = first + (limit - first) / 2;
        if (renderer->lines[middle].show_at <= typed_length)
            first = middle;
        else
            limit = middle;
    }

    return first;
}

static int first_visible_line(const Renderer *renderer, int last_line)
{
    int height = renderer->viewport.bottom - renderer->viewport.top;
    int visible_lines = max(1, height / renderer->line_height);
    return max(0, last_line - visible_lines + 1);
}

void invalidate_typing(HWND window, const Renderer *renderer, int previous_length, int typed_length)
{
    if (!renderer->wrap_width) {
        InvalidateRect(window, NULL, FALSE);
        return;
    }

    int previous_line = last_typed_line(renderer, previous_length);
    int last_line = last_typed_line(renderer, typed_length);
    int first_line = first_visible_line(renderer, last_line);
    RECT dirty = renderer->viewport;
    // Scrolling moves every visible row. Otherwise only the newly typed rows change.
    if (first_line == first_visible_line(renderer, previous_line)) {
        dirty.top += (previous_line - first_line) * renderer->line_height;
        dirty.bottom = min(dirty.bottom, renderer->viewport.top + (last_line - first_line + 1) * renderer->line_height);
    }
    InvalidateRect(window, &dirty, FALSE);
}

static void draw_visible_text(const Renderer *renderer, HDC dc, const RECT *dirty, int typed_length)
{
    RECT viewport = renderer->viewport, clip;
    if (!IntersectRect(&clip, &viewport, dirty))
        return;

    int last_line = last_typed_line(renderer, typed_length);
    int first_line = first_visible_line(renderer, last_line);
    int start_line = first_line + (clip.top - viewport.top) / renderer->line_height;
    int end_line = min(last_line, first_line + (clip.bottom - viewport.top - 1) / renderer->line_height);
    if (start_line > end_line)
        return;

    int start = renderer->lines[start_line].display_start;
    Line last = renderer->lines[last_line];
    int end = end_line == last_line ? last.display_start + typed_length - last.source_start
                                    : renderer->lines[end_line + 1].display_start - 1;
    viewport.top += (start_line - first_line) * renderer->line_height;
    DrawTextW(dc, renderer->wrapped + start, end - start, &viewport, DT_NOPREFIX);
}

void paint_terminal(HWND window, Renderer *renderer, const wchar_t *source, int source_length,
                    int typed_length, bool preview, COLORREF color)
{
    Frame frame;
    if (!begin_frame(window, renderer, &frame, color))
        return;

    UINT dpi = GetDpiForWindow(window);
    if (!renderer->terminal_font || dpi != renderer->font_dpi) {
        HFONT font = make_font(preview ? 8 : 18, (int)dpi, FW_NORMAL);
        if (font) {
            if (renderer->terminal_font)
                DeleteObject(renderer->terminal_font);
            renderer->terminal_font = font;
            renderer->font_dpi = dpi;
            renderer->wrap_width = 0;
        }
    }

    int margin = max(1, MulDiv(10, (int)dpi, 96));
    renderer->viewport = (RECT){margin, margin, max(margin + 1, frame.area.right - margin),
                                max(margin + 1, frame.area.bottom - margin)};
    int width = renderer->viewport.right - renderer->viewport.left;
    HGDIOBJ previous = SelectObject(frame.drawing, renderer->terminal_font ? renderer->terminal_font : GetStockObject(ANSI_FIXED_FONT));
    if (renderer->wrap_width == width || wrap_source(renderer, frame.drawing, width, source, source_length))
        draw_visible_text(renderer, frame.drawing, &frame.paint.rcPaint, typed_length);
    else
        renderer->wrap_width = 0;
    SelectObject(frame.drawing, previous);
    end_frame(window, &frame);
}

static void load_artwork(Artwork *art, HINSTANCE instance, WORD resource_id)
{
    art->loaded = true;
    HRSRC resource = FindResourceW(instance, MAKEINTRESOURCEW(resource_id), RT_RCDATA);
    HGLOBAL data = resource ? LoadResource(instance, resource) : NULL;
    BYTE *bytes = data ? LockResource(data) : NULL;
    if (!bytes)
        return;

    IWICImagingFactory *factory = NULL;
    IWICStream *stream = NULL;
    IWICBitmapDecoder *decoder = NULL;
    IWICBitmapFrameDecode *frame = NULL;
    IWICBitmapSource *converted = NULL;
    UINT width, height;
    if (SUCCEEDED(CoCreateInstance(&CLSID_WICImagingFactory, NULL, CLSCTX_INPROC_SERVER,
                                   &IID_IWICImagingFactory, (void **)&factory)) &&
        SUCCEEDED(IWICImagingFactory_CreateStream(factory, &stream)) &&
        SUCCEEDED(IWICStream_InitializeFromMemory(stream, bytes, SizeofResource(instance, resource))) &&
        SUCCEEDED(IWICImagingFactory_CreateDecoderFromStream(factory, (IStream *)stream, NULL, WICDecodeMetadataCacheOnDemand, &decoder)) &&
        SUCCEEDED(IWICBitmapDecoder_GetFrame(decoder, 0, &frame)) &&
        SUCCEEDED(WICConvertBitmapSource(&GUID_WICPixelFormat32bppPBGRA, (IWICBitmapSource *)frame, &converted)) &&
        SUCCEEDED(IWICBitmapSource_GetSize(converted, &width, &height)) &&
        width > 0 && width <= INT_MAX / 4 && height > 0 && height <= UINT_MAX / (width * 4)) {
        BITMAPINFO info = {0};
        info.bmiHeader.biSize = sizeof(info.bmiHeader);
        info.bmiHeader.biWidth = (LONG)width;
        info.bmiHeader.biHeight = -(LONG)height;
        info.bmiHeader.biPlanes = 1;
        info.bmiHeader.biBitCount = 32;
        info.bmiHeader.biCompression = BI_RGB;
        void *pixels = NULL;
        HBITMAP bitmap = CreateDIBSection(NULL, &info, DIB_RGB_COLORS, &pixels, NULL, 0);
        if (bitmap && SUCCEEDED(IWICBitmapSource_CopyPixels(converted, NULL, width * 4, width * height * 4, pixels))) {
            art->bitmap = bitmap;
            art->width = (int)width;
            art->height = (int)height;
        } else if (bitmap) {
            DeleteObject(bitmap);
        }
    }
    if (converted) IWICBitmapSource_Release(converted);
    if (frame) IWICBitmapFrameDecode_Release(frame);
    if (decoder) IWICBitmapDecoder_Release(decoder);
    if (stream) IWICStream_Release(stream);
    if (factory) IWICImagingFactory_Release(factory);
}

static void draw_artwork(HDC target, const Artwork *art, int x, int y, int width, int height)
{
    HDC source = CreateCompatibleDC(target);
    if (!source)
        return;
    HGDIOBJ previous = SelectObject(source, art->bitmap);
    BLENDFUNCTION blend = {AC_SRC_OVER, 0, 255, AC_SRC_ALPHA};
    AlphaBlend(target, x, y, width, height, source, 0, 0, art->width, art->height, blend);
    SelectObject(source, previous);
    DeleteDC(source);
}

void paint_message(HWND window, Renderer *renderer, Artwork *art, HINSTANCE instance, WORD resource_id,
                   const wchar_t *message, int font_size, bool preview, COLORREF color)
{
    Frame frame;
    if (!begin_frame(window, renderer, &frame, color))
        return;

    if (!art->loaded)
        load_artwork(art, instance, resource_id);

    int dpi = (int)GetDpiForWindow(window);
    int margin = min(MulDiv(20, dpi, 96), min(frame.area.right, frame.area.bottom) / 10);
    int width = frame.area.right - 2 * margin, height = frame.area.bottom - 2 * margin;
    int image_width = 0, image_height = 0, gap = 0;
    if (art->bitmap && height >= 4) {
        double scale = min(width * 0.75 / art->width, height * 0.45 / art->height);
        image_width = max(1, (int)(art->width * scale));
        image_height = max(1, (int)(art->height * scale));
        gap = min(MulDiv(28, dpi, 96), max(1, height / 16));
    }

    int points = preview ? min(font_size, max(1, MulDiv(height, 96, dpi) / 10)) : font_size;
    HFONT font = make_font(points, dpi, FW_BOLD);
    HGDIOBJ previous = SelectObject(frame.drawing, font ? font : GetStockObject(ANSI_FIXED_FONT));
    const UINT flags = DT_NOPREFIX | DT_CENTER | DT_WORDBREAK;
    RECT measure = {0, 0, width, 0};
    DrawTextW(frame.drawing, message, -1, &measure, flags | DT_CALCRECT);
    int text_height = min(measure.bottom, height - image_height - gap);
    int top = margin + (height - image_height - gap - text_height) / 2;
    if (image_height)
        draw_artwork(frame.drawing, art, (frame.area.right - image_width) / 2, top, image_width, image_height);
    int text_top = top + image_height + gap;
    RECT text = {margin, text_top, margin + width, text_top + text_height};
    DrawTextW(frame.drawing, message, -1, &text, flags);
    SelectObject(frame.drawing, previous);
    if (font)
        DeleteObject(font);
    end_frame(window, &frame);
}
