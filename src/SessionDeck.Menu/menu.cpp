// "Open in SessionDeck" for the first menu of Windows 11, which only lists commands of packaged applications.
#include <windows.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <shldisp.h>
#include <exdisp.h>
#include <wrl.h>
#include <string>

using namespace Microsoft::WRL;

static HMODULE module;

static std::wstring AppPath()
{
    wchar_t path[MAX_PATH]{};
    GetModuleFileNameW(module, path, MAX_PATH);
    PathRemoveFileSpecW(path);
    return std::wstring(path) + L"\\SessionDeck.exe";
}

// Explorer starts the application. Started from here it would inherit the identity of the package,
// and Windows could redirect its data to another folder.
static HRESULT RunFromExplorer(const std::wstring& file, const std::wstring& arguments)
{
    ComPtr<IShellWindows> windows;
    HRESULT hr = CoCreateInstance(CLSID_ShellWindows, nullptr, CLSCTX_LOCAL_SERVER, IID_PPV_ARGS(&windows));
    if (FAILED(hr)) return hr;
    VARIANT desktop{}, empty{};
    desktop.vt = VT_I4;
    desktop.lVal = CSIDL_DESKTOP;
    long window = 0;
    ComPtr<IDispatch> dispatch, background, application;
    ComPtr<IServiceProvider> services;
    ComPtr<IShellBrowser> browser;
    ComPtr<IShellView> view;
    ComPtr<IShellFolderViewDual> folder;
    ComPtr<IShellDispatch2> shell;
    hr = windows->FindWindowSW(&desktop, &empty, SWC_DESKTOP, &window, SWFO_NEEDDISPATCH, &dispatch);
    if (hr == S_FALSE) hr = E_FAIL;
    if (SUCCEEDED(hr)) hr = dispatch.As(&services);
    if (SUCCEEDED(hr)) hr = services->QueryService(SID_STopLevelBrowser, IID_PPV_ARGS(&browser));
    if (SUCCEEDED(hr)) hr = browser->QueryActiveShellView(&view);
    if (SUCCEEDED(hr)) hr = view->GetItemObject(SVGIO_BACKGROUND, IID_PPV_ARGS(&background));
    if (SUCCEEDED(hr)) hr = background.As(&folder);
    if (SUCCEEDED(hr)) hr = folder->get_Application(&application);
    if (SUCCEEDED(hr)) hr = application.As(&shell);
    if (FAILED(hr)) return hr;

    VARIANT parameters{}, show{};
    BSTR path = SysAllocString(file.c_str());
    parameters.vt = VT_BSTR;
    parameters.bstrVal = SysAllocString(arguments.c_str());
    show.vt = VT_I4;
    show.lVal = SW_SHOWNORMAL;
    hr = path && parameters.bstrVal ? shell->ShellExecute(path, parameters, empty, empty, show) : E_OUTOFMEMORY;
    SysFreeString(path);
    VariantClear(&parameters);
    return hr;
}

static HRESULT Launch(IShellItem* item)
{
    LPWSTR folder = nullptr;
    HRESULT hr = item->GetDisplayName(SIGDN_FILESYSPATH, &folder);
    if (FAILED(hr)) return hr;
    // The final dot keeps the backslash of a drive root from escaping the closing quote.
    const auto arguments = L"\"" + std::wstring(folder) + L"\\.\"";
    CoTaskMemFree(folder);
    return RunFromExplorer(AppPath(), arguments);
}

class __declspec(uuid("7C2C1D6E-5B0B-4E0C-9E43-0C6A5C1F3B52")) OpenCommand
    : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IExplorerCommand, IObjectWithSite>
{
public:
    IFACEMETHODIMP GetTitle(IShellItemArray*, LPWSTR* title) override { return SHStrDupW(L"Open in SessionDeck", title); }
    IFACEMETHODIMP GetIcon(IShellItemArray*, LPWSTR* icon) override { return SHStrDupW((AppPath() + L",0").c_str(), icon); }
    IFACEMETHODIMP GetToolTip(IShellItemArray*, LPWSTR* tip) override { *tip = nullptr; return E_NOTIMPL; }
    IFACEMETHODIMP GetCanonicalName(GUID* name) override { *name = __uuidof(OpenCommand); return S_OK; }
    IFACEMETHODIMP GetState(IShellItemArray*, BOOL, EXPCMDSTATE* state) override { *state = ECS_ENABLED; return S_OK; }
    IFACEMETHODIMP GetFlags(EXPCMDFLAGS* flags) override { *flags = ECF_DEFAULT; return S_OK; }
    IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** commands) override { *commands = nullptr; return E_NOTIMPL; }

    IFACEMETHODIMP Invoke(IShellItemArray* items, IBindCtx*) override
    {
        DWORD count = 0;
        if (items) items->GetCount(&count);
        if (count == 0) return LaunchCurrentFolder();
        HRESULT hr = S_OK;
        for (DWORD i = 0; i < count && SUCCEEDED(hr); i++)
        {
            ComPtr<IShellItem> item;
            hr = items->GetItemAt(i, &item);
            if (SUCCEEDED(hr)) hr = Launch(item.Get());
        }
        return hr;
    }

    IFACEMETHODIMP SetSite(IUnknown* site) override { _site = site; return S_OK; }
    IFACEMETHODIMP GetSite(REFIID iid, void** site) override
    {
        *site = nullptr;
        return _site ? _site.CopyTo(iid, site) : E_FAIL;
    }

private:
    // A click on the empty area of a folder may arrive without items.
    HRESULT LaunchCurrentFolder()
    {
        ComPtr<IServiceProvider> services;
        ComPtr<IFolderView> view;
        ComPtr<IShellItem> folder;
        if (!_site) return E_FAIL;
        HRESULT hr = _site.As(&services);
        if (SUCCEEDED(hr)) hr = services->QueryService(SID_SFolderView, IID_PPV_ARGS(&view));
        if (SUCCEEDED(hr)) hr = view->GetFolder(IID_PPV_ARGS(&folder));
        return SUCCEEDED(hr) ? Launch(folder.Get()) : hr;
    }

    ComPtr<IUnknown> _site;
};

CoCreatableClass(OpenCommand);

STDAPI DllGetClassObject(REFCLSID clsid, REFIID iid, void** object)
{
    return Module<InProc>::GetModule().GetClassObject(clsid, iid, object);
}

STDAPI DllCanUnloadNow() { return Module<InProc>::GetModule().Terminate() ? S_OK : S_FALSE; }

BOOL APIENTRY DllMain(HMODULE handle, DWORD reason, void*)
{
    if (reason == DLL_PROCESS_ATTACH) { module = handle; DisableThreadLibraryCalls(handle); }
    return TRUE;
}
