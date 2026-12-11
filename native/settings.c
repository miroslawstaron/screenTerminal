#include "terminal.h"
#include "resource.h"

#include <commctrl.h>
#include <roapi.h>
#include <shlobj.h>
#include <stdlib.h>
#include <string.h>
#include <wchar.h>
#include <windows.data.json.h>

typedef __x_ABI_CWindows_CData_CJson_CIJsonObject JsonObject;
typedef __x_ABI_CWindows_CData_CJson_CIJsonObjectStatics JsonObjectFactory;
typedef __x_ABI_CWindows_CData_CJson_CIJsonValue JsonValue;
typedef __x_ABI_CWindows_CData_CJson_CIJsonValueStatics JsonValueFactory;

// Interface IDs from the Windows.Data.Json SDK declarations.
static const IID json_object_factory_id = {
    0x2289f159, 0x54de, 0x45d8, {0xab, 0xcc, 0x22, 0x60, 0x3f, 0xa0, 0x66, 0xa0}
};
static const IID json_value_factory_id = {
    0x5f6b544a, 0x2f53, 0x48e1, {0x91, 0xa3, 0xf7, 0x8b, 0x50, 0xa6, 0x34, 0x5c}
};

static bool settings_folder(wchar_t folder[MAX_PATH])
{
    PWSTR local = NULL;
    if (FAILED(SHGetKnownFolderPath(&FOLDERID_LocalAppData, KF_FLAG_DONT_VERIFY, NULL, &local)))
        return false;

    int written = swprintf(folder, MAX_PATH, L"%ls\\TerminalSelfWriter", local);
    CoTaskMemFree(local);
    return written > 0;
}

static HSTRING make_string(const wchar_t *text)
{
    HSTRING result = NULL;
    WindowsCreateString(text, (UINT32)wcslen(text), &result);
    return result;
}

static HRESULT get_factory(const wchar_t *name, const IID *id, void **factory)
{
    HSTRING class_name = make_string(name);
    HRESULT result = class_name ? RoGetActivationFactory(class_name, id, factory) : E_OUTOFMEMORY;
    WindowsDeleteString(class_name);
    return result;
}

static HSTRING read_settings_text(void)
{
    wchar_t folder[MAX_PATH], path[MAX_PATH];
    if (!settings_folder(folder) || swprintf(path, MAX_PATH, L"%ls\\settings.json", folder) < 0)
        return NULL;

    HANDLE file = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_DELETE, NULL,
                              OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
    if (file == INVALID_HANDLE_VALUE)
        return NULL;

    HSTRING text = NULL;
    LARGE_INTEGER size;
    if (GetFileSizeEx(file, &size) && size.QuadPart > 0 && size.QuadPart <= 1024 * 1024) {
        DWORD length = (DWORD)size.QuadPart, read_count;
        char *bytes = malloc(length);
        if (bytes && ReadFile(file, bytes, length, &read_count, NULL) && read_count == length) {
            int offset = length >= 3 && memcmp(bytes, "\xef\xbb\xbf", 3) == 0 ? 3 : 0;
            int count = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, bytes + offset,
                                            (int)length - offset, NULL, 0);
            wchar_t *wide = count > 0 ? malloc((size_t)count * sizeof(*wide)) : NULL;
            if (wide && MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, bytes + offset,
                                             (int)length - offset, wide, count) == count)
                WindowsCreateString(wide, (UINT32)count, &text);
            free(wide);
        }
        free(bytes);
    }
    CloseHandle(file);
    return text;
}

static int get_number(JsonObject *object, const wchar_t *name, int min, int max, int fallback)
{
    HSTRING key = make_string(name);
    double value = 0;
    HRESULT result = key ? object->lpVtbl->GetNamedNumber(object, key, &value) : E_OUTOFMEMORY;
    WindowsDeleteString(key);
    return SUCCEEDED(result) && value >= min && value <= max && value == (int)value
        ? (int)value
        : fallback;
}

void load_settings(Settings *settings)
{
    *settings = (Settings){ .font_size = 32, .message_duration = 10 };
    HSTRING text = read_settings_text();
    if (!text)
        return;

    JsonObjectFactory *factory = NULL;
    JsonObject *object = NULL;
    boolean parsed = FALSE;
    if (SUCCEEDED(get_factory(RuntimeClass_Windows_Data_Json_JsonObject, &json_object_factory_id, (void **)&factory)) &&
        SUCCEEDED(factory->lpVtbl->TryParse(factory, text, &object, &parsed)) && parsed) {
        HSTRING key = make_string(L"Message");
        HSTRING message = NULL;
        if (key && SUCCEEDED(object->lpVtbl->GetNamedString(object, key, &message))) {
            UINT32 length;
            const wchar_t *value = WindowsGetStringRawBuffer(message, &length);
            settings->message = malloc(((size_t)length + 1) * sizeof(*settings->message));
            if (settings->message) {
                memcpy(settings->message, value, length * sizeof(*value));
                settings->message[length] = L'\0';
            }
        }
        WindowsDeleteString(message);
        WindowsDeleteString(key);
        settings->font_size = get_number(object, L"FontSize", MIN_FONT_SIZE, MAX_FONT_SIZE, 32);
        settings->typing_duration = get_number(object, L"TypingDurationSeconds", 0, MAX_TYPING_DURATION, 0);
        settings->message_duration = get_number(object, L"MessageDurationSeconds", MIN_MESSAGE_DURATION, MAX_MESSAGE_DURATION, 10);
    }
    if (object)
        object->lpVtbl->Release(object);
    if (factory)
        factory->lpVtbl->Release(factory);
    WindowsDeleteString(text);
}

const wchar_t *settings_message(const Settings *settings)
{
    return settings->message ? settings->message : DEFAULT_MESSAGE;
}

static HSTRING encode_message(const wchar_t *message)
{
    JsonValueFactory *factory = NULL;
    JsonValue *value = NULL;
    HSTRING text = make_string(message), encoded = NULL;
    if ((text || !*message) &&
        SUCCEEDED(get_factory(RuntimeClass_Windows_Data_Json_JsonValue, &json_value_factory_id, (void **)&factory)) &&
        SUCCEEDED(factory->lpVtbl->CreateStringValue(factory, text, &value)))
        value->lpVtbl->Stringify(value, &encoded);

    if (value)
        value->lpVtbl->Release(value);
    if (factory)
        factory->lpVtbl->Release(factory);
    WindowsDeleteString(text);
    return encoded;
}

static bool replace_settings_file(const char *text, DWORD length)
{
    wchar_t folder[MAX_PATH], path[MAX_PATH], temporary[MAX_PATH];
    if (!settings_folder(folder) || swprintf(path, MAX_PATH, L"%ls\\settings.json", folder) < 0 ||
        (!CreateDirectoryW(folder, NULL) && GetLastError() != ERROR_ALREADY_EXISTS) ||
        !GetTempFileNameW(folder, L"mst", 0, temporary))
        return false;

    bool saved = false;
    HANDLE file = CreateFileW(temporary, GENERIC_WRITE, 0, NULL, TRUNCATE_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
    if (file != INVALID_HANDLE_VALUE) {
        DWORD written;
        saved = WriteFile(file, text, length, &written, NULL) && written == length && FlushFileBuffers(file);
        CloseHandle(file);
        saved = saved && MoveFileExW(temporary, path, MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH);
    }
    if (!saved)
        DeleteFileW(temporary);
    return saved;
}

static bool save_settings(const Settings *settings)
{
    HSTRING message = encode_message(settings_message(settings));
    if (!message)
        return false;

    UINT32 length;
    const wchar_t *encoded = WindowsGetStringRawBuffer(message, &length);
    size_t capacity = (size_t)length + 160;
    wchar_t *json = malloc(capacity * sizeof(*json));
    int chars = json ? swprintf(json, capacity,
        L"{\"Message\":%ls,\"FontSize\":%d,\"TypingDurationSeconds\":%d,\"MessageDurationSeconds\":%d}",
        encoded, settings->font_size, settings->typing_duration, settings->message_duration) : -1;
    WindowsDeleteString(message);
    int count = chars > 0 ? WideCharToMultiByte(CP_UTF8, WC_ERR_INVALID_CHARS, json, chars, NULL, 0, NULL, NULL) : 0;
    char *bytes = count > 0 ? malloc((size_t)count) : NULL;
    bool saved = bytes && WideCharToMultiByte(CP_UTF8, WC_ERR_INVALID_CHARS, json, chars, bytes, count, NULL, NULL) == count &&
                 replace_settings_file(bytes, (DWORD)count);
    free(bytes);
    free(json);
    return saved;
}

static void init_number(HWND dialog, int edit, int spin, int min, int max, int value)
{
    SendDlgItemMessageW(dialog, spin, UDM_SETBUDDY, (WPARAM)GetDlgItem(dialog, edit), 0);
    SendDlgItemMessageW(dialog, spin, UDM_SETRANGE32, (WPARAM)min, max);
    SendDlgItemMessageW(dialog, spin, UDM_SETPOS32, 0, value);
}

static bool read_number(HWND dialog, int field, UINT min, UINT max, int *result)
{
    BOOL translated;
    UINT value = GetDlgItemInt(dialog, field, &translated, FALSE);
    if (!translated || value < min || value > max) {
        SetFocus(GetDlgItem(dialog, field));
        return false;
    }
    *result = (int)value;
    return true;
}

static void save_dialog(HWND dialog)
{
    Settings settings = {0};
    if (!read_number(dialog, IDC_FONT_SIZE, MIN_FONT_SIZE, MAX_FONT_SIZE, &settings.font_size) ||
        !read_number(dialog, IDC_TYPING_DURATION, 0, MAX_TYPING_DURATION, &settings.typing_duration) ||
        !read_number(dialog, IDC_MESSAGE_DURATION, MIN_MESSAGE_DURATION, MAX_MESSAGE_DURATION, &settings.message_duration)) {
        MessageBoxW(dialog, L"Enter a font size from 8 to 72, a typing duration from 0 to 300, and a message duration from 1 to 300.",
                    L"M's terminal settings", MB_OK | MB_ICONWARNING);
        return;
    }
    int length = GetWindowTextLengthW(GetDlgItem(dialog, IDC_MESSAGE));
    settings.message = calloc((size_t)length + 1, sizeof(*settings.message));
    if (settings.message)
        GetDlgItemTextW(dialog, IDC_MESSAGE, settings.message, length + 1);
    bool saved = settings.message && save_settings(&settings);
    free(settings.message);
    if (saved)
        EndDialog(dialog, IDOK);
    else
        MessageBoxW(dialog, L"The settings file could not be saved.", L"M's terminal settings", MB_OK | MB_ICONERROR);
}

static INT_PTR CALLBACK settings_dialog(HWND dialog, UINT message, WPARAM wparam, LPARAM lparam)
{
    if (message == WM_INITDIALOG) {
        const Settings *settings = (const Settings *)lparam;
        SetDlgItemTextW(dialog, IDC_MESSAGE, settings_message(settings));
        init_number(dialog, IDC_FONT_SIZE, IDC_FONT_SPIN, MIN_FONT_SIZE, MAX_FONT_SIZE, settings->font_size);
        init_number(dialog, IDC_TYPING_DURATION, IDC_TYPING_SPIN, 0, MAX_TYPING_DURATION, settings->typing_duration);
        init_number(dialog, IDC_MESSAGE_DURATION, IDC_MESSAGE_SPIN, MIN_MESSAGE_DURATION, MAX_MESSAGE_DURATION, settings->message_duration);
        return TRUE;
    }
    if (message == WM_COMMAND) {
        switch (LOWORD(wparam)) {
        case IDOK:
            save_dialog(dialog);
            return TRUE;
        case IDCANCEL:
            EndDialog(dialog, IDCANCEL);
            return TRUE;
        }
    }
    return FALSE;
}

int configure_saver(HINSTANCE instance, HWND owner, const Settings *settings)
{
    const INITCOMMONCONTROLSEX controls = { sizeof(controls), ICC_UPDOWN_CLASS };
    InitCommonControlsEx(&controls);
    return DialogBoxParamW(instance, MAKEINTRESOURCEW(IDD_SETTINGS), owner, settings_dialog, (LPARAM)settings) == -1 ? 1 : 0;
}
