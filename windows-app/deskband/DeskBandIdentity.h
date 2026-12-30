#pragma once

#include <windows.h>

namespace BirthdayReminderTaskbar {

inline constexpr CLSID BandId = {0xe7303928, 0x7b08, 0x4d70, {0x88, 0x6e, 0x9c, 0x07, 0x76, 0xa7, 0xb1, 0xec}};

inline bool IsWindows10() {
    using VersionFunction = LONG (WINAPI*)(OSVERSIONINFOEXW*);
    auto versionFunction = reinterpret_cast<VersionFunction>(GetProcAddress(GetModuleHandleW(L"ntdll.dll"), "RtlGetVersion"));
    OSVERSIONINFOEXW version{};
    version.dwOSVersionInfoSize = sizeof(version);
    return versionFunction && versionFunction(&version) == 0 && version.wProductType == VER_NT_WORKSTATION
        && version.dwMajorVersion == 10 && version.dwBuildNumber >= 10240 && version.dwBuildNumber < 22000;
}

}
