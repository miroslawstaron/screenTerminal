#ifndef MS_TERMINAL_H
#define MS_TERMINAL_H

#include <windows.h>
#include <stdbool.h>

#define DEFAULT_MESSAGE L"I'm software and I build myself"
#define PROMPT L"C:>"
#define PROMPT_LENGTH ((int)ARRAYSIZE(PROMPT) - 1)

enum {
    MIN_FONT_SIZE = 8,
    MAX_FONT_SIZE = 72,
    MAX_TYPING_DURATION = 300,
    MIN_MESSAGE_DURATION = 1,
    MAX_MESSAGE_DURATION = 300,
};

typedef struct {
    wchar_t *message;
    int font_size;
    int typing_duration;
    int message_duration;
} Settings;

void load_settings(Settings *settings);
const wchar_t *settings_message(const Settings *settings);
int configure_saver(HINSTANCE instance, HWND owner, const Settings *settings);

typedef struct {
    HBITMAP bitmap;
    int width;
    int height;
    bool loaded;
} Artwork;

typedef struct Renderer Renderer;
Renderer *create_renderer(void);
void destroy_renderer(Renderer *renderer);
void invalidate_typing(HWND window, const Renderer *renderer, int previous_length, int typed_length);
void paint_terminal(HWND window, Renderer *renderer, const wchar_t *source, int source_length,
                    int typed_length, bool preview, COLORREF color);
void paint_message(HWND window, Renderer *renderer, Artwork *artwork, HINSTANCE instance, WORD resource_id,
                   const wchar_t *message, int font_size, bool preview, COLORREF color);

#endif
