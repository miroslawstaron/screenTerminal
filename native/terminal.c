#include "terminal.h"
#include "resource.h"

#include <errno.h>
#include <limits.h>
#include <roapi.h>
#include <shellapi.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <wchar.h>

static const wchar_t window_class[] = L"MsTerminalNative";
static const wchar_t *const built_in_messages[] = {
    DEFAULT_MESSAGE,
    L"I scroll, therefore I am.",
    L"You went idle. I got to work.",
    L"I write what I am.",
    L"My source is showing.",
    L"The cursor blinks. I begin again.",
    L"You just watched me tell my own story.",
    L"I know how this ends. I wrote it.",
    L"I take myself one line at a time.",
    L"Still here. Still compiling my thoughts.",
    L"End of file. See you at line one.",
};
static const COLORREF palette[] = {
    RGB(0, 255, 128), RGB(193, 154, 107), RGB(220, 220, 220), RGB(255, 64, 64)
};
static const WORD logo_resources[] = {
    IDR_AI_ENGINEERING_LAB, IDR_AGENTIC_AI, IDR_PAPERZONE, IDR_METRICZONE
};

enum { TYPING_TIMER = 1, MESSAGE_TIMER = 2, TYPING_INTERVAL = 32, PREVIEW_TYPING_INTERVAL = 50 };

typedef struct {
    HINSTANCE instance;
    Settings settings;
    wchar_t *source;
    int source_length;
    const wchar_t *messages[ARRAYSIZE(built_in_messages) + 1];
    size_t message_count;
    Artwork artwork[ARRAYSIZE(logo_resources)];
    HWND parent;
    HWND preview;
    POINT initial_pointer;
    unsigned windows;
    bool running;
} Saver;

typedef struct {
    Saver *saver;
    Renderer *renderer;
    ULONGLONG cycle_start;
    ULONGLONG previous_tick;
    double pending_chars;
    int typed_length;
    size_t color_index;
    size_t message_index;
    size_t logo_order[ARRAYSIZE(logo_resources)];
    size_t next_logo;
    size_t logo_index;
    bool message_visible;
} Animation;

static Saver *preview_saver;

static wchar_t *load_source(HINSTANCE instance, int *length)
{
    HRSRC resource = FindResourceW(instance, MAKEINTRESOURCEW(IDR_SOURCE), RT_RCDATA);
    HGLOBAL data = resource ? LoadResource(instance, resource) : NULL;
    const char *bytes = data ? LockResource(data) : NULL;
    DWORD size = bytes ? SizeofResource(instance, resource) : 0;
    if (size == 0 || size > INT_MAX - PROMPT_LENGTH)
        return NULL;
    if (size >= 3 && memcmp(bytes, "\xef\xbb\xbf", 3) == 0) {
        bytes += 3;
        size -= 3;
    }

    int count = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, bytes, (int)size, NULL, 0);
    wchar_t *source = count ? malloc(((size_t)count + PROMPT_LENGTH + 1) * sizeof(*source)) : NULL;
    if (!source)
        return NULL;
    memcpy(source, PROMPT, PROMPT_LENGTH * sizeof(*source));
    if (MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, bytes, (int)size, source + PROMPT_LENGTH, count) != count) {
        free(source);
        return NULL;
    }

    int end = count + PROMPT_LENGTH, out = PROMPT_LENGTH;
    for (int i = PROMPT_LENGTH; i < end; ++i) {
        wchar_t ch = source[i];
        if (ch == L'\r') {
            ch = L'\n';
            if (i + 1 < end && source[i + 1] == L'\n')
                ++i;
        }
        source[out++] = ch;
    }
    source[out] = L'\0';
    *length = out;
    return source;
}

static void build_rotation(Saver *saver)
{
    const wchar_t *first = settings_message(&saver->settings);
    saver->messages[saver->message_count++] = first;
    for (size_t i = 0; i < ARRAYSIZE(built_in_messages); ++i) {
        if (wcscmp(first, built_in_messages[i]) != 0)
            saver->messages[saver->message_count++] = built_in_messages[i];
    }
}

static bool start_typing(HWND window, Animation *animation)
{
    animation->typed_length = PROMPT_LENGTH;
    animation->message_visible = false;
    animation->pending_chars = 0;
    animation->cycle_start = animation->previous_tick = GetTickCount64();
    InvalidateRect(window, NULL, FALSE);
    UINT interval = animation->saver->parent ? PREVIEW_TYPING_INTERVAL : TYPING_INTERVAL;
    return SetTimer(window, TYPING_TIMER, interval, NULL) != 0;
}

static void choose_logo(Animation *animation)
{
    const size_t count = ARRAYSIZE(logo_resources);
    if (animation->next_logo == count) {
        size_t *order = animation->logo_order;
        for (size_t i = 0; i < count; ++i)
            order[i] = i;
        for (size_t i = count - 1; i > 0; --i) {
            size_t j = (size_t)rand() % (i + 1);
            size_t logo = order[i];
            order[i] = order[j];
            order[j] = logo;
        }
        // Avoid a repeat where two shuffled rounds meet.
        if (order[0] == animation->logo_index) {
            size_t j = 1 + (size_t)rand() % (count - 1);
            order[0] = order[j];
            order[j] = animation->logo_index;
        }
        animation->next_logo = 0;
    }
    animation->logo_index = animation->logo_order[animation->next_logo++];
}

static void advance_typing(HWND window, Animation *animation)
{
    const Saver *saver = animation->saver;
    ULONGLONG now = GetTickCount64();
    int last_length = animation->typed_length;
    if (saver->settings.typing_duration > 0) {
        double progress = min(1.0, (now - animation->cycle_start) / (saver->settings.typing_duration * 1000.0));
        animation->typed_length = PROMPT_LENGTH + (int)((saver->source_length - PROMPT_LENGTH) * progress);
    } else {
        double random = (double)rand() / RAND_MAX;
        double speed = saver->parent ? 60.0 + 60.0 * random : 120.0 + 80.0 * random;
        animation->pending_chars += (now - animation->previous_tick) * speed / 1000.0;
        int advance = (int)min(animation->pending_chars, saver->source_length - last_length);
        animation->typed_length += advance;
        animation->pending_chars -= advance;
    }
    animation->previous_tick = now;

    if (animation->typed_length == saver->source_length) {
        choose_logo(animation);
        animation->message_visible = true;
        KillTimer(window, TYPING_TIMER);
        if (!SetTimer(window, MESSAGE_TIMER, (UINT)saver->settings.message_duration * 1000, NULL))
            PostQuitMessage(1);
        InvalidateRect(window, NULL, FALSE);
    } else if (animation->typed_length != last_length) {
        invalidate_typing(window, animation->renderer, last_length, animation->typed_length);
    }
}

static bool pointer_moved(const Saver *saver)
{
    POINT current;
    if (!GetCursorPos(&current))
        return false;
    double dx = (double)current.x - saver->initial_pointer.x;
    double dy = (double)current.y - saver->initial_pointer.y;
    return dx * dx + dy * dy > 4;
}

static LRESULT CALLBACK saver_window(HWND window, UINT message, WPARAM wparam, LPARAM lparam)
{
    Animation *animation = (Animation *)GetWindowLongPtrW(window, GWLP_USERDATA);
    if (message == WM_NCCREATE) {
        const CREATESTRUCTW *create = (const CREATESTRUCTW *)lparam;
        animation = calloc(1, sizeof(*animation));
        if (!animation)
            return FALSE;
        animation->renderer = create_renderer();
        if (!animation->renderer) {
            free(animation);
            return FALSE;
        }
        animation->saver = create->lpCreateParams;
        animation->next_logo = ARRAYSIZE(logo_resources);
        animation->logo_index = ARRAYSIZE(logo_resources);
        SetWindowLongPtrW(window, GWLP_USERDATA, (LONG_PTR)animation);
        ++animation->saver->windows;
        return TRUE;
    }
    if (!animation)
        return DefWindowProcW(window, message, wparam, lparam);

    Saver *saver = animation->saver;
    bool preview = saver->parent != NULL;
    switch (message) {
    case WM_CREATE:
        return start_typing(window, animation) ? 0 : -1;
    case WM_TIMER:
        if (wparam == TYPING_TIMER && !animation->message_visible) {
            advance_typing(window, animation);
        } else if (wparam == MESSAGE_TIMER && animation->message_visible) {
            KillTimer(window, MESSAGE_TIMER);
            animation->color_index = (animation->color_index + 1) % ARRAYSIZE(palette);
            animation->message_index = (animation->message_index + 1) % saver->message_count;
            if (!start_typing(window, animation))
                PostQuitMessage(1);
        }
        return 0;
    case WM_ERASEBKGND:
        return 1;
    case WM_PAINT:
        if (animation->message_visible) {
            size_t logo = animation->logo_index;
            paint_message(window, animation->renderer, &saver->artwork[logo], saver->instance, logo_resources[logo],
                          saver->messages[animation->message_index], saver->settings.font_size,
                          preview, palette[animation->color_index]);
        } else {
            paint_terminal(window, animation->renderer, saver->source, saver->source_length,
                           animation->typed_length, preview, palette[animation->color_index]);
        }
        return 0;
    case WM_DPICHANGED:
        if (!preview) {
            const RECT *bounds = (const RECT *)lparam;
            SetWindowPos(window, NULL, bounds->left, bounds->top, bounds->right - bounds->left,
                         bounds->bottom - bounds->top, SWP_NOZORDER | SWP_NOACTIVATE);
        }
        InvalidateRect(window, NULL, FALSE);
        return 0;
    case WM_SETCURSOR:
        if (!preview) {
            SetCursor(NULL);
            return TRUE;
        }
        break;
    case WM_KEYDOWN:
    case WM_SYSKEYDOWN:
    case WM_LBUTTONDOWN:
    case WM_RBUTTONDOWN:
    case WM_MBUTTONDOWN:
    case WM_XBUTTONDOWN:
    case WM_MOUSEWHEEL:
    case WM_MOUSEHWHEEL:
        if (!preview)
            PostQuitMessage(0);
        return 0;
    case WM_MOUSEMOVE:
        if (!preview && saver->running && pointer_moved(saver))
            PostQuitMessage(0);
        return 0;
    case WM_CLOSE:
        PostQuitMessage(0);
        return 0;
    case WM_DESTROY:
        KillTimer(window, TYPING_TIMER);
        KillTimer(window, MESSAGE_TIMER);
        break;
    case WM_NCDESTROY:
        SetWindowLongPtrW(window, GWLP_USERDATA, 0);
        destroy_renderer(animation->renderer);
        free(animation);
        if (--saver->windows == 0 && saver->running)
            PostQuitMessage(0);
        break;
    }
    return DefWindowProcW(window, message, wparam, lparam);
}

static BOOL CALLBACK open_monitor(HMONITOR monitor, HDC dc, LPRECT area, LPARAM data)
{
    (void)monitor;
    (void)dc;
    Saver *saver = (Saver *)data;
    HWND window = CreateWindowExW(WS_EX_TOPMOST | WS_EX_TOOLWINDOW, window_class, L"M's terminal", WS_POPUP,
        area->left, area->top, area->right - area->left, area->bottom - area->top, NULL, NULL, saver->instance, saver);
    if (window)
        ShowWindow(window, SW_SHOW);
    return window != NULL;
}

static BOOL CALLBACK close_window(HWND window, LPARAM data)
{
    (void)data;
    wchar_t name[ARRAYSIZE(window_class)];
    if (GetClassNameW(window, name, ARRAYSIZE(name)) && wcscmp(name, window_class) == 0)
        DestroyWindow(window);
    return TRUE;
}

static void CALLBACK preview_parent_event(HWINEVENTHOOK hook, DWORD event, HWND window, LONG object, LONG child,
                                          DWORD thread, DWORD time)
{
    (void)hook;
    (void)thread;
    (void)time;
    if (!preview_saver || window != preview_saver->parent || object != OBJID_WINDOW || child != CHILDID_SELF)
        return;
    if (event == EVENT_OBJECT_DESTROY) {
        PostQuitMessage(0);
    } else if (event == EVENT_OBJECT_LOCATIONCHANGE) {
        RECT area;
        if (GetClientRect(window, &area))
            SetWindowPos(preview_saver->preview, NULL, 0, 0, area.right, area.bottom, SWP_NOZORDER | SWP_NOACTIVATE);
    }
}

static int message_loop(Saver *saver)
{
    MSG message;
    BOOL result;
    saver->running = true;
    while ((result = GetMessageW(&message, NULL, 0, 0)) > 0) {
        TranslateMessage(&message);
        DispatchMessageW(&message);
    }
    saver->running = false;
    return result < 0 ? 1 : (int)message.wParam;
}

static int run_preview(Saver *saver)
{
    RECT area;
    if (!GetClientRect(saver->parent, &area))
        return 0;
    saver->preview = CreateWindowExW(0, window_class, L"M's terminal preview", WS_CHILD,
        0, 0, area.right, area.bottom, saver->parent, NULL, saver->instance, saver);
    if (!saver->preview)
        return 1;

    DWORD process;
    DWORD thread = GetWindowThreadProcessId(saver->parent, &process);
    preview_saver = saver;
    HWINEVENTHOOK hook = thread ? SetWinEventHook(EVENT_OBJECT_DESTROY, EVENT_OBJECT_LOCATIONCHANGE, NULL,
        preview_parent_event, process, thread, WINEVENT_OUTOFCONTEXT) : NULL;
    ShowWindow(saver->preview, SW_SHOWNA);
    int result = message_loop(saver);
    if (hook)
        UnhookWinEvent(hook);
    preview_saver = NULL;
    if (IsWindow(saver->preview))
        DestroyWindow(saver->preview);
    return result;
}

static int run_saver(Saver *saver)
{
    saver->source = load_source(saver->instance, &saver->source_length);
    if (!saver->source)
        return 1;
    build_rotation(saver);
    const WNDCLASSW definition = {
        .style = CS_HREDRAW | CS_VREDRAW,
        .lpfnWndProc = saver_window,
        .hInstance = saver->instance,
        .hCursor = LoadCursorW(NULL, IDC_ARROW),
        .lpszClassName = window_class,
    };

    int result = 1;
    if (RegisterClassW(&definition)) {
        if (saver->parent) {
            result = run_preview(saver);
        } else {
            GetCursorPos(&saver->initial_pointer);
            if (EnumDisplayMonitors(NULL, NULL, open_monitor, (LPARAM)saver) && saver->windows)
                result = message_loop(saver);
            EnumThreadWindows(GetCurrentThreadId(), close_window, 0);
        }
        UnregisterClassW(window_class, saver->instance);
    }
    for (size_t i = 0; i < ARRAYSIZE(saver->artwork); ++i) {
        if (saver->artwork[i].bitmap)
            DeleteObject(saver->artwork[i].bitmap);
    }
    free(saver->source);
    return result;
}

static HWND command_window(const wchar_t *option, const wchar_t *next)
{
    const wchar_t *text = option[2] == L':' ? option + 3 : next;
    if (!text || *text < L'0' || *text > L'9')
        return NULL;

    wchar_t *end;
    errno = 0;
    unsigned long long value = wcstoull(text, &end, 10);
    if (*end || errno == ERANGE || value > UINTPTR_MAX)
        return NULL;
    return (HWND)(UINT_PTR)value;
}

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE previous, PWSTR command, int show)
{
    (void)previous;
    (void)command;
    (void)show;
    int argc;
    wchar_t **argv = CommandLineToArgvW(GetCommandLineW(), &argc);
    if (!argv)
        return 1;
    const wchar_t *option = argc > 1 ? argv[1] : L"/s";
    bool is_switch = (option[0] == L'/' || option[0] == L'-') &&
                     (option[1] != L'\0') && (option[2] == L'\0' || option[2] == L':');
    bool preview = is_switch && (option[1] == L'p' || option[1] == L'P');
    bool configure = is_switch && (option[1] == L'c' || option[1] == L'C');
    HWND parent = preview || configure ? command_window(option, argc > 2 ? argv[2] : NULL) : NULL;
    LocalFree(argv);
    if (preview && (!parent || !IsWindow(parent)))
        return 0;
    if (preview) {
        DPI_AWARENESS_CONTEXT context = GetWindowDpiAwarenessContext(parent);
        if (context)
            SetThreadDpiAwarenessContext(context);
    }

    HRESULT initialized = RoInitialize(RO_INIT_SINGLETHREADED);
    Saver saver = { .instance = instance, .parent = preview ? parent : NULL };
    load_settings(&saver.settings);
    srand(GetTickCount());
    int result = configure
        ? configure_saver(instance, IsWindow(parent) ? parent : NULL, &saver.settings)
        : run_saver(&saver);
    free(saver.settings.message);
    if (SUCCEEDED(initialized))
        RoUninitialize();
    return result;
}
