#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <commctrl.h>
#include <shobjidl.h>
#include <shlguid.h>
#include <uxtheme.h>
#include <winternl.h>
#include <cstring>
#include <new>

namespace {
const CLSID BandId = {0xe7303928, 0x7b08, 0x4d70, {0x88, 0x6e, 0x9c, 0x07, 0x76, 0xa7, 0xb1, 0xec}};
const wchar_t StateName[] = L"Local\\BirthdayReminder.TaskbarState.v1";
const wchar_t OpenName[] = L"Local\\BirthdayReminder.TaskbarOpen.v1";
const DWORD StateVersion = 1;
const UINT_PTR UpdateTimer = 1;
volatile LONG moduleReferences = 0;

struct BandState {
    LONG sequence;
    DWORD version;
    DWORD date;
    DWORD background;
    DWORD foreground;
    DWORD appProcess;
    wchar_t text[160];
};
static_assert(sizeof(BandState) == 344, "DeskBand state layout must match TaskbarReminder.cs");

bool IsWindows10() {
    using VersionFunction = LONG (WINAPI*)(OSVERSIONINFOEXW*);
    auto versionFunction = reinterpret_cast<VersionFunction>(GetProcAddress(GetModuleHandleW(L"ntdll.dll"), "RtlGetVersion"));
    OSVERSIONINFOEXW version{};
    version.dwOSVersionInfoSize = sizeof(version);
    return versionFunction && versionFunction(&version) == 0 && version.wProductType == VER_NT_WORKSTATION
        && version.dwMajorVersion == 10 && version.dwBuildNumber >= 10240 && version.dwBuildNumber < 22000;
}

DWORD Today() {
    SYSTEMTIME now{};
    GetLocalTime(&now);
    return now.wYear * 10000u + now.wMonth * 100u + now.wDay;
}

BandState ReadState() {
    BandState state{};
    HANDLE mapping = OpenFileMappingW(FILE_MAP_READ, FALSE, StateName);
    if (!mapping) return state;
    const auto* source = static_cast<const BandState*>(MapViewOfFile(mapping, FILE_MAP_READ, 0, 0, sizeof(BandState)));
    if (source) {
        const auto* sequence = reinterpret_cast<const volatile LONG*>(&source->sequence);
        LONG before = *sequence;
        MemoryBarrier();
        if (!(before & 1)) std::memcpy(&state, source, sizeof(state));
        MemoryBarrier();
        if (before != *sequence || state.version != StateVersion || state.date != Today()) state = {};
        UnmapViewOfFile(source);
    }
    CloseHandle(mapping);
    state.sequence = 0;
    state.text[159] = L'\0';
    return state;
}

COLORREF Color(DWORD rgb) { return RGB((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }

class Band final : public IDeskBand2, public IObjectWithSite, public IPersistStream, public IInputObject {
public:
    Band() { InterlockedIncrement(&moduleReferences); }
    ~Band() { SetSite(nullptr); InterlockedDecrement(&moduleReferences); }

    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid, void** result) override {
        if (!result) return E_POINTER;
        *result = nullptr;
        if (iid == IID_IUnknown || iid == IID_IOleWindow || iid == IID_IDockingWindow || iid == IID_IDeskBand || iid == IID_IDeskBand2)
            *result = static_cast<IDeskBand2*>(this);
        else if (iid == IID_IObjectWithSite) *result = static_cast<IObjectWithSite*>(this);
        else if (iid == IID_IPersist || iid == IID_IPersistStream) *result = static_cast<IPersistStream*>(this);
        else if (iid == IID_IInputObject) *result = static_cast<IInputObject*>(this);
        else return E_NOINTERFACE;
        AddRef();
        return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return InterlockedIncrement(&references_); }
    ULONG STDMETHODCALLTYPE Release() override {
        ULONG remaining = InterlockedDecrement(&references_);
        if (!remaining) delete this;
        return remaining;
    }

    HRESULT STDMETHODCALLTYPE GetWindow(HWND* result) override {
        if (!result) return E_POINTER;
        *result = window_;
        return window_ ? S_OK : E_FAIL;
    }
    HRESULT STDMETHODCALLTYPE ContextSensitiveHelp(BOOL) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE ShowDW(BOOL show) override {
        if (window_) ShowWindow(window_, show ? SW_SHOWNA : SW_HIDE);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE CloseDW(DWORD) override {
        if (window_) {
            DestroyWindow(window_);
            window_ = nullptr;
        }
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE ResizeBorderDW(LPCRECT, IUnknown*, BOOL) override { return E_NOTIMPL; }

    HRESULT STDMETHODCALLTYPE GetBandInfo(DWORD, DWORD, DESKBANDINFO* info) override {
        if (!info) return E_POINTER;
        if (info->dwMask & DBIM_MINSIZE) info->ptMinSize = {125, 22};
        if (info->dwMask & DBIM_MAXSIZE) info->ptMaxSize = {-1, -1};
        if (info->dwMask & DBIM_INTEGRAL) info->ptIntegral = {1, 1};
        if (info->dwMask & DBIM_ACTUAL) info->ptActual = {200, 25};
        if (info->dwMask & DBIM_TITLE) info->wszTitle[0] = L'\0';
        if (info->dwMask & DBIM_MODEFLAGS) info->dwModeFlags = DBIMF_NORMAL;
        info->dwMask &= ~(DBIM_TITLE | DBIM_BKCOLOR);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE CanRenderComposited(BOOL* result) override {
        if (!result) return E_POINTER;
        *result = TRUE;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE SetCompositionState(BOOL enabled) override {
        composited_ = enabled;
        if (window_) InvalidateRect(window_, nullptr, FALSE);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetCompositionState(BOOL* result) override {
        if (!result) return E_POINTER;
        *result = composited_;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE SetSite(IUnknown* site) override {
        if (site) site->AddRef();
        CloseDW(0);
        if (site_) site_->Release();
        site_ = site;
        if (!site_) return S_OK;

        IOleWindow* parent = nullptr;
        HWND host = nullptr;
        HRESULT result = site_->QueryInterface(IID_IOleWindow, reinterpret_cast<void**>(&parent));
        if (SUCCEEDED(result)) {
            result = parent->GetWindow(&host);
            parent->Release();
        }
        if (FAILED(result) || !host) {
            SetSite(nullptr);
            return FAILED(result) ? result : E_FAIL;
        }
        window_ = CreateWindowExW(0, L"STATIC", L"Birthday Reminder", WS_CHILD | WS_TABSTOP | SS_NOTIFY,
            0, 0, 0, 0, host, nullptr, nullptr, nullptr);
        if (!window_ || !SetWindowSubclass(window_, WindowProcedure, 1, reinterpret_cast<DWORD_PTR>(this))) {
            SetSite(nullptr);
            return E_FAIL;
        }
        state_ = ReadState();
        SetTimer(window_, UpdateTimer, 1000, nullptr);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetSite(REFIID iid, void** result) override {
        if (!result) return E_POINTER;
        *result = nullptr;
        return site_ ? site_->QueryInterface(iid, result) : E_FAIL;
    }
    HRESULT STDMETHODCALLTYPE GetClassID(CLSID* result) override {
        if (!result) return E_POINTER;
        *result = BandId;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE IsDirty() override { return S_FALSE; }
    HRESULT STDMETHODCALLTYPE Load(IStream*) override { return S_OK; }
    HRESULT STDMETHODCALLTYPE Save(IStream*, BOOL) override { return S_OK; }
    HRESULT STDMETHODCALLTYPE GetSizeMax(ULARGE_INTEGER* size) override {
        if (!size) return E_POINTER;
        size->QuadPart = 0;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE UIActivateIO(BOOL active, MSG*) override {
        if (active && window_) SetFocus(window_);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE HasFocusIO() override {
        return window_ && GetFocus() == window_ ? S_OK : S_FALSE;
    }
    HRESULT STDMETHODCALLTYPE TranslateAcceleratorIO(MSG* message) override {
        if (message && message->message == WM_KEYDOWN && (message->wParam == VK_RETURN || message->wParam == VK_SPACE)) {
            OpenApp();
            return S_OK;
        }
        return S_FALSE;
    }

private:
    static LRESULT CALLBACK WindowProcedure(HWND window, UINT message, WPARAM wparam, LPARAM lparam, UINT_PTR subclass, DWORD_PTR context) {
        auto& band = *reinterpret_cast<Band*>(context);
        switch (message) {
        case WM_PAINT: {
            PAINTSTRUCT paint{};
            HDC dc = BeginPaint(window, &paint);
            band.Paint(dc);
            EndPaint(window, &paint);
            return 0;
        }
        case WM_PRINTCLIENT:
            band.Paint(reinterpret_cast<HDC>(wparam));
            return 0;
        case WM_ERASEBKGND: return 1;
        case WM_TIMER:
            if (wparam == UpdateTimer) {
                BandState current = ReadState();
                if (std::memcmp(&band.state_, &current, sizeof(current)) != 0) {
                    band.state_ = current;
                    InvalidateRect(window, nullptr, FALSE);
                }
                return 0;
            }
            break;
        case WM_LBUTTONDOWN:
        case WM_LBUTTONDBLCLK:
            return 0;
        case WM_LBUTTONUP:
            band.OpenApp();
            return 0;
        case WM_KEYDOWN:
            if (wparam == VK_RETURN || wparam == VK_SPACE) {
                band.OpenApp();
                return 0;
            }
            break;
        case WM_SETFOCUS:
        case WM_KILLFOCUS:
            band.ReportFocus(message == WM_SETFOCUS);
            break;
        case WM_NCDESTROY:
            KillTimer(window, UpdateTimer);
            RemoveWindowSubclass(window, WindowProcedure, subclass);
            band.window_ = nullptr;
            break;
        }
        return DefSubclassProc(window, message, wparam, lparam);
    }

    void Paint(HDC dc) const {
        RECT bounds{};
        GetClientRect(window_, &bounds);
        if (!state_.text[0]) {
            if (FAILED(DrawThemeParentBackground(window_, dc, &bounds)))
                FillRect(dc, &bounds, GetSysColorBrush(COLOR_BTNFACE));
            return;
        }
        HBRUSH brush = CreateSolidBrush(Color(state_.background));
        FillRect(dc, &bounds, brush);
        DeleteObject(brush);
        HGDIOBJ previous = SelectObject(dc, GetStockObject(DEFAULT_GUI_FONT));
        SetBkMode(dc, TRANSPARENT);
        SetTextColor(dc, Color(state_.foreground));
        InflateRect(&bounds, -6, 0);
        DrawTextW(dc, state_.text, -1, &bounds, DT_SINGLELINE | DT_VCENTER | DT_END_ELLIPSIS | DT_NOPREFIX);
        SelectObject(dc, previous);
    }

    void OpenApp() const {
        HANDLE event = OpenEventW(EVENT_MODIFY_STATE, FALSE, OpenName);
        if (!event) return;
        if (state_.appProcess) AllowSetForegroundWindow(state_.appProcess);
        SetEvent(event);
        CloseHandle(event);
    }

    void ReportFocus(BOOL active) {
        IInputObjectSite* input = nullptr;
        if (site_ && SUCCEEDED(site_->QueryInterface(IID_IInputObjectSite, reinterpret_cast<void**>(&input)))) {
            input->OnFocusChangeIS(static_cast<IInputObject*>(this), active);
            input->Release();
        }
    }

    LONG references_ = 1;
    HWND window_ = nullptr;
    IUnknown* site_ = nullptr;
    BOOL composited_ = FALSE;
    BandState state_{};
};

class Factory final : public IClassFactory {
public:
    Factory() { InterlockedIncrement(&moduleReferences); }
    ~Factory() { InterlockedDecrement(&moduleReferences); }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid, void** result) override {
        if (!result) return E_POINTER;
        *result = nullptr;
        if (iid != IID_IUnknown && iid != IID_IClassFactory) return E_NOINTERFACE;
        *result = static_cast<IClassFactory*>(this);
        AddRef();
        return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return InterlockedIncrement(&references_); }
    ULONG STDMETHODCALLTYPE Release() override {
        ULONG remaining = InterlockedDecrement(&references_);
        if (!remaining) delete this;
        return remaining;
    }
    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer, REFIID iid, void** result) override {
        if (!result) return E_POINTER;
        *result = nullptr;
        if (outer) return CLASS_E_NOAGGREGATION;
        auto* band = new (std::nothrow) Band;
        if (!band) return E_OUTOFMEMORY;
        HRESULT status = band->QueryInterface(iid, result);
        band->Release();
        return status;
    }
    HRESULT STDMETHODCALLTYPE LockServer(BOOL lock) override {
        if (lock) InterlockedIncrement(&moduleReferences);
        else InterlockedDecrement(&moduleReferences);
        return S_OK;
    }
private:
    LONG references_ = 1;
};
}

extern "C" HRESULT WINAPI DllGetClassObject(REFCLSID classId, REFIID iid, void** result) {
    if (!result) return E_POINTER;
    *result = nullptr;
    if (classId != BandId || !IsWindows10()) return CLASS_E_CLASSNOTAVAILABLE;
    auto* factory = new (std::nothrow) Factory;
    if (!factory) return E_OUTOFMEMORY;
    HRESULT status = factory->QueryInterface(iid, result);
    factory->Release();
    return status;
}

extern "C" HRESULT WINAPI DllCanUnloadNow() {
    return InterlockedCompareExchange(&moduleReferences, 0, 0) == 0 ? S_OK : S_FALSE;
}
