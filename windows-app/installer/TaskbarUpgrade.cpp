#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <msiquery.h>
#include <shobjidl.h>
#include <cwchar>
#include "../deskband/DeskBandIdentity.h"

namespace {
using BirthdayReminderTaskbar::BandId;
using BirthdayReminderTaskbar::IsWindows10;

constexpr CLSID TrayDeskBandClass = {0xe6442437, 0x6c68, 0x4f52, {0x94, 0xdd, 0x2c, 0xfe, 0xd2, 0x67, 0xef, 0xb9}};
constexpr wchar_t RestoreProperty[] = L"BirthdayRestoreTaskbarBand";
constexpr wchar_t BandFilename[] = L"BirthdayReminder.Taskbar.3.dll";

void Log(MSIHANDLE session, PCWSTR message) {
    MSIHANDLE record = MsiCreateRecord(1);
    if (!record) return;
    MsiRecordSetStringW(record, 0, L"Birthday Reminder taskbar: [1]");
    MsiRecordSetStringW(record, 1, message);
    MsiProcessMessage(session, INSTALLMESSAGE_INFO, record);
    MsiCloseHandle(record);
}

bool UsesInstalledBand(MSIHANDLE session) {
    wchar_t installedPath[32768];
    DWORD pathLength = ARRAYSIZE(installedPath);
    if (MsiGetTargetPathW(session, L"INSTALLFOLDER", installedPath, &pathLength) != ERROR_SUCCESS
        || wcscat_s(installedPath, ARRAYSIZE(installedPath), BandFilename) != 0
        || GetFileAttributesW(installedPath) == INVALID_FILE_ATTRIBUTES)
        return false;

    wchar_t clsid[40];
    if (!StringFromGUID2(BandId, clsid, ARRAYSIZE(clsid))) return false;
    wchar_t key[128] = L"Software\\Classes\\CLSID\\";
    if (wcscat_s(key, ARRAYSIZE(key), clsid) != 0
        || wcscat_s(key, ARRAYSIZE(key), L"\\InprocServer32") != 0)
        return false;
    wchar_t server[32768];
    DWORD bytes = sizeof(server);
    return RegGetValueW(HKEY_CURRENT_USER, key, nullptr, RRF_RT_REG_SZ, nullptr, server, &bytes) == ERROR_SUCCESS
        && CompareStringOrdinal(server, -1, installedPath, -1, TRUE) == CSTR_EQUAL;
}

class TrayConnection {
    HRESULT apartment = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);

public:
    ITrayDeskBand* tray = nullptr;

    TrayConnection() {
        if (SUCCEEDED(apartment) || apartment == RPC_E_CHANGED_MODE)
            CoCreateInstance(TrayDeskBandClass, nullptr, CLSCTX_LOCAL_SERVER, __uuidof(ITrayDeskBand),
                reinterpret_cast<void**>(&tray));
    }

    ~TrayConnection() {
        if (tray) tray->Release();
        if (SUCCEEDED(apartment)) CoUninitialize();
    }

    TrayConnection(const TrayConnection&) = delete;
    TrayConnection& operator=(const TrayConnection&) = delete;
};

bool SetVisibility(ITrayDeskBand& tray, bool show) {
    const HRESULT expected = show ? S_OK : S_FALSE;
    bool requested = false;
    // Explorer applies the change asynchronously. A busy Explorer can reject the initial RPC.
    for (unsigned attempt = 0; attempt < 40; ++attempt) {
        HRESULT visibility = tray.IsDeskBandShown(BandId);
        if (visibility == expected) return true;
        if (!requested && SUCCEEDED(visibility)) {
            HRESULT result = show ? tray.ShowDeskBand(BandId) : tray.HideDeskBand(BandId);
            if (FAILED(result) && result != RPC_E_CALL_REJECTED && result != RPC_E_SERVERCALL_RETRYLATER)
                return false;
            requested = SUCCEEDED(result);
        }
        Sleep(50);
    }
    return false;
}
}

extern "C" __declspec(dllexport) UINT WINAPI HideUpgradeTaskbarBand(MSIHANDLE session) {
    if (!IsWindows10() || !GetShellWindow() || !UsesInstalledBand(session)) return ERROR_SUCCESS;

    TrayConnection connection;
    if (!connection.tray || connection.tray->IsDeskBandShown(BandId) != S_OK) return ERROR_SUCCESS;
    // Save the original state before asking Explorer to hide the band.
    if (MsiSetPropertyW(session, RestoreProperty, L"1") != ERROR_SUCCESS) return ERROR_SUCCESS;

    Log(session, SetVisibility(*connection.tray, false) ? L"Hidden for upgrade."
        : L"Could not confirm that Explorer hid the panel. Continuing with Windows Installer file handling.");
    return ERROR_SUCCESS;
}

extern "C" __declspec(dllexport) UINT WINAPI RestoreUpgradeTaskbarBand(MSIHANDLE session) {
    wchar_t restore[2];
    DWORD length = ARRAYSIZE(restore);
    if (MsiGetPropertyW(session, RestoreProperty, restore, &length) != ERROR_SUCCESS || wcscmp(restore, L"1") != 0
        || !GetShellWindow() || !UsesInstalledBand(session))
        return ERROR_SUCCESS;

    TrayConnection connection;
    Log(session, connection.tray && SetVisibility(*connection.tray, true) ? L"Visibility restored."
        : L"Could not confirm restoration of the panel. It can be enabled from the Windows taskbar menu.");
    return ERROR_SUCCESS;
}
