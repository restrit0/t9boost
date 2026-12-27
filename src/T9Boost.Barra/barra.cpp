// Zoom dos ícones da barra de tarefas, usado pelo Windows Glass do T9Boost.
//
// Baseado no módulo "Taskbar Icon Pop-Up Animation" 1.1.0, de VibeHurt (https://github.com/VibeHurt), publicado no repositório de módulos do
// Windhawk sob a licença MIT. O texto da licença está em AVISOS-DE-TERCEIROS.md. Mudanças do T9Boost, marcadas com "T9Boost" no código:
//   - o movimento é interpolado pelo compositor do Windows, na taxa do monitor, e não desenhado a cada passo do relógio de 16 ms;
//   - os programas mostram o mesmo desenho de 48 pontos com o ponteiro longe, e não só durante o zoom;
//   - a cor é multiplicada pela transparência, sem contorno claro;
//   - a previsão do tempo fica parada;
//   - sem os textos da bandeja redesenhados, que o T9Boost não usa, e sem Direct2D, Direct3D e DirectWrite.
//
// Não acessa a rede nem o registro e não grava nada. Roda só no Explorador. Compile com compilar.sh.

#include <windhawk_utils.h>
#undef GetCurrentTime
#include <deque>
#include <winrt/Windows.UI.h>
#include <memory>
#include <winrt/Windows.UI.Xaml.Automation.h>
#include <dwmapi.h>
#include <shlobj.h>
#include <shobjidl.h>
#include <array>
#include <cstring>
#include <cwchar>
#include <string>
#include <winrt/Windows.Storage.Streams.h>
#include <winrt/Windows.UI.Xaml.Data.h>
#include <winrt/Windows.UI.Xaml.Controls.h>
#include <winrt/Windows.UI.Xaml.Media.Imaging.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.UI.Composition.Desktop.h>
#include <winrt/Windows.UI.Input.h>
#include <winrt/Windows.UI.Xaml.Hosting.h>
#include <winrt/Windows.UI.Xaml.Input.h>
#include <winrt/Windows.UI.Xaml.Media.h>

#include <algorithm>
#include <atomic>
#include <cmath>
#include <mutex>
#include <string_view>
#include <vector>

namespace {
using namespace winrt;
using namespace Windows::UI::Xaml;
using namespace Windows::UI::Composition;
using Hosting::ElementCompositionPreview;
using Media::VisualTreeHelper;
using Windows::Foundation::Rect;

// ICompositorDesktopInterop, declared in the Windows SDK desktop interop
// header.
struct DesktopInterop : IUnknown {
  virtual HRESULT STDMETHODCALLTYPE CreateDesktopWindowTarget(HWND, BOOL,
                                                              void**) = 0;
  virtual HRESULT STDMETHODCALLTYPE EnsureOnThread(DWORD) = 0;
};
constexpr GUID desktopIID{0x29e691fa,
                          0x4567,
                          0x4dca,
                          {0xb3, 0x19, 0xd0, 0xf2, 0x07, 0xeb, 0x68, 0x07}};
constexpr wchar_t className[] = L"Windhawk_" WH_MOD_ID;
extern "C" IMAGE_DOS_HEADER __ImageBase;
HINSTANCE Module() { return reinterpret_cast<HINSTANCE>(&__ImageBase); }

std::atomic<bool> stopping{false};
std::atomic<int> maxPercent{130}, radiusPx{140};
std::atomic<bool> systemButtons{true}, trayButtons{false}, magnify{true};
std::atomic<bool> enlargeNotificationIcons{false};
std::mutex windowLock;

struct IconPixels {

  static constexpr int side = 48;
  std::array<unsigned char, side * side * 4> data{};
};

// Run on a worker. Only load icons, never launch or resolve the shortcut.
bool ReadIcon(const wchar_t* path, IconPixels& out) {
  winrt::com_ptr<IShellItemImageFactory> factory;
  if (FAILED(SHCreateItemFromParsingName(path, nullptr,
          IID_IShellItemImageFactory, factory.put_void()))) return false;
  HBITMAP bitmap{};
  constexpr int n = IconPixels::side;
  if (FAILED(factory->GetImage({n,n}, SIIGBF_ICONONLY, &bitmap)) || !bitmap)
    return false;
  BITMAP bm{};
  bool ok = false;
  if (GetObjectW(bitmap, sizeof(bm), &bm) && bm.bmWidth == n && bm.bmHeight == n) {
    BITMAPINFO info{};
    info.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    info.bmiHeader.biWidth = n;
    info.bmiHeader.biHeight = -n;
    info.bmiHeader.biPlanes = 1;
    info.bmiHeader.biBitCount = 32;
    HDC dc = CreateCompatibleDC(nullptr);
    if (dc) {
      ok = GetDIBits(dc, bitmap, 0, n, out.data.data(), &info, DIB_RGB_COLORS) == n;
      DeleteDC(dc);
    }
  }
  DeleteObject(bitmap);
  if (!ok) return false;
  // T9Boost: Windows returns straight alpha for some icons. Clamping it left a light outline.
  unsigned covered = 0;
  bool straight = false;
  for (size_t i=0; i<out.data.size(); i+=4) {
    const unsigned a = out.data[i+3];
    if (a > 128) ++covered;
    for (int j=0;j<3;++j) straight |= out.data[i+j] > a;
  }
  if (straight)
    for (size_t i=0; i<out.data.size(); i+=4)
      for (int j=0;j<3;++j)
        out.data[i+j] = (out.data[i+j] * out.data[i+3] + 127) / 255;
  return covered > 96;
}
// The shell worker owns all path resolution and icon I/O. Only pixels cross threads.
HANDLE wakeEvent{}, iconThread{};
std::atomic<bool> useHD{true};

std::wstring ParseButtonId(std::wstring_view value) {
  constexpr std::wstring_view prefix=L"Appid: ";
  if (!value.starts_with(prefix) || value.size()>2048 ||
      value.find(L'\0')!=value.npos) return {};
  return std::wstring(value.substr(prefix.size()));
}

bool LoadAppIcon(const std::wstring& id, IconPixels& pixels) {
  if (id.empty() || id.size()>2048 || id.find(L'\0')!=id.npos ||
      id.find_first_of(L"/*?\"<>|")!=id.npos) return false;
  std::wstring path;
  if (id.size()>38 && id[0]==L'{' && id[38]==L'\\') {
    GUID folder{};
    if (FAILED(CLSIDFromString(id.substr(0,38).c_str(),&folder))) return false;
    PWSTR raw=nullptr;
    HRESULT result=SHGetKnownFolderPath(folder,KF_FLAG_DONT_VERIFY,nullptr,&raw);
    std::unique_ptr<wchar_t,decltype(&CoTaskMemFree)> root(raw,CoTaskMemFree);
    if (FAILED(result) || !raw) return false;
    path=std::wstring(raw)+id.substr(38);
  } else if (id.find_first_of(L"\\:")!=id.npos) {
    path=id;
  }
  if (!path.empty()) {
    if (path.size()<4 || path[1]!=L':' || path[2]!=L'\\' ||
        !((path[0]>=L'A' && path[0]<=L'Z') || (path[0]>=L'a' && path[0]<=L'z')) ||
        path.find(L':',2)!=path.npos || path.find(L"\\..\\")!=path.npos ||
        path.ends_with(L"\\..") || path.ends_with(L"\\")) return false;
    wchar_t drive[]={path[0],L':',L'\\',0};
    auto type=GetDriveTypeW(drive);
    if (type!=DRIVE_FIXED && type!=DRIVE_REMOVABLE && type!=DRIVE_RAMDISK) return false;
  }
  if (ReadIcon((L"shell:AppsFolder\\"+id).c_str(),pixels)) return true;
  return !path.empty() && ReadIcon(path.c_str(),pixels);
}

enum class IconState { Pending, Ready, Missing };
struct IconJob {
  std::wstring id;
  IconPixels pixels;
  std::atomic<IconState> state{IconState::Pending};
  ULONGLONG expires{};
};
using Job = std::shared_ptr<IconJob>;
std::mutex jobsLock;
std::vector<Job> jobs;
std::deque<Job> requests;

Job RequestIcon(const std::wstring& id, ULONGLONG now) {
  if (id.empty() || !useHD || stopping || !wakeEvent) return {};
  std::lock_guard guard(jobsLock);
  std::erase_if(jobs,[now](const Job& j) {
    return j->state.load()!=IconState::Pending && now>=j->expires;
  });
  for (const auto& j:jobs) if (j->id==id) return j;
  if (requests.size()>=32) return {};
  if (jobs.size()>=96) {
    auto it=std::find_if(jobs.begin(),jobs.end(),[](const Job& j){
      return j->state.load()!=IconState::Pending;
    });
    if(it==jobs.end()) return {};
    jobs.erase(it);
  }
  auto j=std::make_shared<IconJob>();
  j->id=id;
  jobs.push_back(j);
  try { requests.push_back(j); } catch (...) { jobs.pop_back(); throw; }
  SetEvent(wakeEvent);
  return j;
}

DWORD WINAPI InitIcons(void*) {
  if (FAILED(CoInitializeEx(nullptr,COINIT_APARTMENTTHREADED))) return 0;
  while (!stopping) {
    MSG m{};
    while (!stopping && PeekMessageW(&m,nullptr,0,0,PM_REMOVE)) {
      TranslateMessage(&m);
      DispatchMessageW(&m);
    }
    if (stopping) break;
    Job job;
    {
      std::lock_guard guard(jobsLock);
      if (!useHD) { requests.clear(); jobs.clear(); }
      if (!requests.empty()) {
        job=requests.front();
        requests.pop_front();
      }
    }
    if (!job) {
      if (MsgWaitForMultipleObjectsEx(1,&wakeEvent,INFINITE,QS_ALLINPUT,
                                      MWMO_INPUTAVAILABLE)==WAIT_FAILED) break;
      continue;
    }
    bool ok=false;
    try { ok=useHD && !stopping && LoadAppIcon(job->id,job->pixels); }
    catch (...) {}
    job->expires=GetTickCount64()+(ok?300000:5000);
    job->state.store(ok?IconState::Ready:IconState::Missing);
  }
  CoUninitialize();
  return 0;
}

using Writable = Media::Imaging::WriteableBitmap;
struct IconOverride {
  Controls::Image image{nullptr};
  Media::ImageSource original{nullptr};
  Writable replacement{nullptr};
  void Reset() noexcept {
    try {
      // Don't undo an icon update made by the application during hover.
      if (image && image.Source() == replacement &&
          !image.GetBindingExpression(Controls::Image::SourceProperty()))
        image.Source(original);
    } catch (...) {}
    image = nullptr;
    original = nullptr;
    replacement = nullptr;
  }
};

struct Button {
  FrameworkElement owner{nullptr}, content{nullptr};
  Visual native{nullptr};
  Visual copy{nullptr};
  bool direct{}, app{};
  Job job;
  Controls::Image pendingImage{nullptr};
  std::wstring appliedId;
  Media::ImageSource pendingSource{nullptr};
  void CancelIcon() noexcept {
    job.reset();
    pendingImage=nullptr;
    pendingSource=nullptr;
  }
  IconOverride hd;
  CompositionVisualSurface surface{nullptr};
  float originalOpacity{}, scale{1};
  Rect lastBounds{};
  float lastScale{};
  bool hidden{};
  bool lastZoom{};
  bool trayButton{};
  bool notificationIcon{};
  bool systemButton{};
  bool appOpacityAnimation{};
  float angle{};
  bool angleKnown{};
  ULONGLONG preparingSince{};
  ULONGLONG restingSince{};
  Windows::Foundation::IAsyncAction prepared{nullptr};
  Windows::Foundation::IAsyncAction restoreCommit{nullptr};
  ULONGLONG fadeStart{};
};
struct Session {
  struct Entry { Rect r; float distance; };
  std::vector<Entry> entries;
  const DWORD thread = GetCurrentThreadId();
  HWND bar{}, window{};
  FrameworkElement frame{nullptr};
  bool watchingTrayEntry{};
  bool settled{};
  POINT lastCursor{};
  Compositor compositor{nullptr};
  Desktop::DesktopWindowTarget target{nullptr};
  ContainerVisual scene{nullptr};
  std::vector<Button> buttons;
  std::vector<Button> scanBuffer;
  POINT rootOrigin{};
  RECT barRect{};
  std::vector<std::pair<std::weak_ptr<IconJob>,Writable>> bitmaps;
  bool directFailed{};
  int overlayDepth{};
  float dpi{};
  ULONGLONG lastTick{}, lastScan{};
  LONGLONG lastStep{};
  ImplicitAnimationCollection glide{nullptr};
  ULONGLONG idleSince{};
  bool invalidated{};
};
// T9Boost: a WM_TIMER step every 16 to 31 ms is visible as stutter. Each step now only sets where the icon should be, and the compositor
// slides it there at the refresh rate of the monitor. The slide outlasts a step, so a new one always starts from a moving icon.
constexpr int glideMs = 34;
constexpr UINT stepMs = USER_TIMER_MINIMUM;
ImplicitAnimationCollection Glide(Session& s) {
  if (s.glide) return s.glide;
  auto all = s.compositor.CreateImplicitAnimationCollection();
  auto linear = s.compositor.CreateLinearEasingFunction();
  for (auto name : {L"Offset", L"Scale"}) {
    auto move = s.compositor.CreateVector3KeyFrameAnimation();
    move.InsertExpressionKeyFrame(1.f, L"this.FinalValue", linear);
    move.Duration(std::chrono::milliseconds(glideMs));
    move.Target(name);
    all.Insert(name, move);
  }
  s.glide = all;
  return all;
}
// Seconds since the previous step. GetTickCount64 only advances every 15 ms.
float SinceStep(const Session& s) {
  LARGE_INTEGER now{}, unit{};
  QueryPerformanceCounter(&now);
  QueryPerformanceFrequency(&unit);
  return s.lastStep ? float(double(now.QuadPart - s.lastStep) / double(unit.QuadPart)) : 1.f;
}
// Taskbars can share a XAML thread. Only their owner thread may use the
// returned session. Unload requests destruction through the popup's HWND.
std::vector<Session*> sessions;
Session* FindSession(HWND hwnd) {
  const DWORD thread = GetCurrentThreadId();
  std::lock_guard guard(windowLock);
  for (auto s : sessions)
    if (s->thread == thread && (s->bar == hwnd || s->window == hwnd))
      return s;
  return nullptr;
}
bool Publish(Session* s) {
  std::lock_guard guard(windowLock);
  if (stopping) return false;
  for (auto other : sessions)
    if (other->bar == s->bar) return false;
  sessions.push_back(s);
  return true;
}
bool IsTaskbar(HWND bar) {
  wchar_t cls[64]{};
  DWORD pid{};
  return bar && GetWindowThreadProcessId(bar, &pid) &&
         pid == GetCurrentProcessId() && GetClassNameW(bar, cls, 64) &&
         (!wcscmp(cls, L"Shell_TrayWnd") ||
          !wcscmp(cls, L"Shell_SecondaryTrayWnd"));
}
bool Contains(std::wstring_view s, std::wstring_view key) {
  return s.find(key) != s.npos;
}
// Do not animate our own visibility changes. Do not edit the collection
// in place: the shell can share it with unrelated buttons.
void SetAppOpacity(const Visual& visual, float value) {
  auto animations = visual.ImplicitAnimations();
  if (!animations || !animations.HasKey(L"Opacity")) {
    visual.Opacity(value);
    return;
  }
  visual.ImplicitAnimations(nullptr);
  try {
    visual.Opacity(value);
  } catch (...) {
    visual.ImplicitAnimations(animations);
    throw;
  }
  visual.ImplicitAnimations(animations);
}
void Restore(Button& b, Session& s) noexcept {
  b.direct=false;
  b.CancelIcon();
  b.appliedId.clear();
  // Release the source before the shell reuses the taskbar button.
  b.hd.Reset();
  if (b.hidden) {
    try {
      if (b.app) SetAppOpacity(b.native, b.originalOpacity);
      else b.native.Opacity(b.originalOpacity);
    } catch (...) {
      try { b.native.Opacity(b.originalOpacity); } catch (...) {}
    }
    b.hidden = false;
  }
  if (b.copy) {
    try {
      s.scene.Children().Remove(b.copy);
    } catch (...) {
    }
    b.copy = nullptr;
    b.surface = nullptr;
  }
  b.scale = 1;
  b.lastScale = 0;
  b.preparingSince = 0;
  b.restingSince = 0;
  b.prepared = nullptr;
  b.restoreCommit = nullptr;
  b.fadeStart = 0;
}
void ReturnToNative(Button& b, Session& s, ULONGLONG now) {
  // Restore while the original is still hidden, before the handoff commit.
  b.hd.Reset();
  // Avoid drawing translucent system glyphs twice during the handoff.
  if (b.systemButton || b.appOpacityAnimation) {
    Restore(b, s);
    return;
  }
  // The original can have an implicit fade-in. Keep the live surface at
  // its native position until the restore has reached the compositor.
  if (b.hidden) {
    b.native.Opacity(b.originalOpacity);
    b.hidden = false;
    b.restoreCommit = s.compositor.RequestCommitAsync();
  }
  if (b.restoreCommit &&
      b.restoreCommit.Status() == Windows::Foundation::AsyncStatus::Started)
    return;
  // With no explicit opacity trigger, retain the release fallback only
  // through the restore commit. No extra 180 ms fade for applications.
  if (b.app) {
    Restore(b, s);
    return;
  }
  if (!b.fadeStart) b.fadeStart = now;
  const auto elapsed = now - b.fadeStart;
  if (elapsed >= 180)
    Restore(b, s);
  else if (elapsed > 80)
    b.copy.Opacity(b.originalOpacity * (180 - elapsed) / 100.f);
}
void Idle(Session& s) {
  for (auto& b : s.buttons) Restore(b, s);
  s.buttons.clear();
  s.scanBuffer.clear();
  KillTimer(s.window, 1);
  ShowWindow(s.window, SW_HIDE);
  s.lastScan = s.lastTick = 0;
  s.lastStep = 0;
  s.watchingTrayEntry = false;
  s.settled = false;
  s.idleSince = GetTickCount64();
  if (!stopping) SetTimer(s.window, 3, 120000, nullptr);
  KillTimer(s.window, 2);
  POINT cursor{};
  RECT bounds{};
  if (!stopping && !s.invalidated && systemButtons && trayButtons &&
      GetCursorPos(&cursor) &&
      GetWindowRect(s.bar, &bounds) && PtInRect(&bounds, cursor) &&
      GetAncestor(WindowFromPoint(cursor), GA_ROOT) == s.bar)
    SetTimer(s.window, 2, 45, nullptr);
}
bool HasLanguageLabel(DependencyObject const& node, int& budget) {
  if (!node || --budget < 0) return false;
  if (auto text=node.try_as<Controls::TextBlock>()) {
    auto value=text.Text();
    for (wchar_t ch:value)
      if (ch>32 && ch<0xD800) return true;
    return false;
  }
  for (int i=0,n=VisualTreeHelper::GetChildrenCount(node);i<n && budget>0;++i)
    if (HasLanguageLabel(VisualTreeHelper::GetChild(node,i),budget)) return true;
  return false;
}
bool IsNotificationIcon(FrameworkElement const& element, std::wstring_view cls) {
  if (cls==L"SystemTray.NotifyIconView") return true;
  if (cls!=L"SystemTray.IconView") return false;
  auto parent=VisualTreeHelper::GetParent(element);
  for (int i=0;parent && i<16;++i,parent=VisualTreeHelper::GetParent(parent)) {
    auto f=parent.try_as<FrameworkElement>();
    if (!f) continue;
    auto name=f.Name();
    if (name==L"MainStack") return true;
    if (name==L"NonActivatableStack") {
      int budget=40;
      return !HasLanguageLabel(element,budget);
    }
  }
  return false;
}
void Collect(DependencyObject const& node, std::vector<Button>& out,
             int depth) {
  if (!node || depth > 24) return;
  auto element = node.try_as<FrameworkElement>();
  if (element) {
    auto cls = get_class_name(element);
    auto name = element.Name();
    // The far-edge button contains an ordinary SystemTray.IconView.
    // Skip its whole stack before considering any of those descendants.
    if (Contains(name, L"ShowDesktop") || Contains(cls, L"ShowDesktop")) return;
    const bool tray = cls.starts_with(L"SystemTray.");
    if ((tray || Contains(name, L"SystemTray")) &&
        !(systemButtons && trayButtons))
      return;
    const bool trayButton = tray && (cls == L"SystemTray.OmniButton" ||
                                     cls == L"SystemTray.NotifyIconView" ||
                                     cls == L"SystemTray.ChevronIconView" ||
                                     cls == L"SystemTray.IconView" ||
                                     cls == L"SystemTray.CopilotIcon");
    const bool button =
        cls == L"Taskbar.TaskListButton" || trayButton ||
        (systemButtons &&
         (Contains(cls, L"ExperienceToggleButton") ||
          Contains(cls, L"SearchBoxButton") ||
          Contains(cls, L"SearchIconButton") ||
          Contains(cls, L"TaskViewButton") ||
          Contains(cls, L"SearchButton") ||
          name == L"StartButton" || name == L"TaskViewButton"));
    if (button && VisualTreeHelper::GetChildrenCount(node) == 1) {
      auto child =
          VisualTreeHelper::GetChild(node, 0).try_as<FrameworkElement>();
      if (child && child.ActualWidth() > 0 && child.ActualHeight() > 0) {
        Button b;
        b.owner = element;
        b.content = child;
        b.trayButton = trayButton;
        b.notificationIcon = trayButton && IsNotificationIcon(element,cls);
        b.app = cls == L"Taskbar.TaskListButton";
        b.systemButton = !trayButton && cls != L"Taskbar.TaskListButton";
        b.native = ElementCompositionPreview::GetElementVisual(element);
        out.push_back(std::move(b));
      }
      return;
    }
  }
  for (int i = 0, n = VisualTreeHelper::GetChildrenCount(node); i < n; ++i)
    Collect(VisualTreeHelper::GetChild(node, i), out, depth + 1);
}
bool PanelAvailable(HWND bar, RECT& rect) {
  DWORD cloaked{};
  if (!bar || !IsWindowVisible(bar) ||
      (SUCCEEDED(DwmGetWindowAttribute(bar, DWMWA_CLOAKED, &cloaked,
                                       sizeof(cloaked))) &&
       cloaked) ||
      !GetWindowRect(bar, &rect) ||
      IsRectEmpty(&rect))
    return false;
  HWND fg = GetForegroundWindow();
  if (!fg || fg == bar || fg == GetShellWindow()) return true;
  wchar_t cls[32]{};
  GetClassNameW(fg, cls, 32);
  if (!wcscmp(cls, L"WorkerW") || !wcscmp(cls, L"Progman")) return true;
  MONITORINFO mi{}; mi.cbSize=sizeof(mi);
  RECT r{};
  if (!GetMonitorInfoW(MonitorFromWindow(bar, MONITOR_DEFAULTTONEAREST), &mi))
    return false;
  if (FAILED(DwmGetWindowAttribute(fg, DWMWA_EXTENDED_FRAME_BOUNDS, &r,
                                   sizeof(r))) &&
      !GetWindowRect(fg, &r))
    return false;
  return r.left > mi.rcMonitor.left || r.right < mi.rcMonitor.right ||
         r.top > mi.rcMonitor.top || r.bottom < mi.rcMonitor.bottom;
}

bool AboveTaskbar(HWND window, HWND bar) {
  for (HWND w = GetWindow(bar, GW_HWNDPREV); w; w = GetWindow(w, GW_HWNDPREV))
    if (w == window) return true;
  return false;
}
bool Vertical(const RECT& bar) {
  return bar.bottom - bar.top > bar.right - bar.left;
}
struct Layout {
  bool vertical;
  int depth;
  RECT popup;
  float anchor;
};
Layout Geometry(const RECT& bar, const RECT& monitor, int peak, float dpi,
                int previousDepth) {
  const bool vertical = Vertical(bar);
  const bool nearEdge = vertical
      ? bar.left - monitor.left < monitor.right - bar.right
      : bar.top - monitor.top < monitor.bottom - bar.bottom;
  const int thickness = vertical ? bar.right - bar.left : bar.bottom - bar.top;
  const int depth = std::max({2 * thickness, previousDepth,
      int(std::ceil((thickness + 4 * dpi) * (peak / 100.f)))});
  RECT popup = bar;
  if (vertical) {
    popup.left = nearEdge ? bar.left : bar.right - depth;
    popup.right = popup.left + depth;
  } else {
    popup.top = nearEdge ? bar.top : bar.bottom - depth;
    popup.bottom = popup.top + depth;
  }
  return {vertical, depth, popup, nearEdge ? 0.f : float(depth)};
}
struct Center { float x, y; };
Center Position(const Layout& layout, float screenX, float screenY, float scale) {
  float x = screenX - layout.popup.left;
  float y = screenY - layout.popup.top;
  float& cross = layout.vertical ? x : y;
  cross = layout.anchor + (cross - layout.anchor) * scale;
  return {x, y};
}
// Keep the scaled tray content inside this taskbar, excluding the transparent
// sampling gutter. Use popup-local pixels even on monitors left of the primary.
void FitTrayCenter(Center& center, const Layout& layout, const Rect& bounds,
                   float imageScale) {
  if (imageScale <= 1.f) return;
  const bool vertical = layout.vertical;
  const auto& p = layout.popup;
  const float span = vertical ? p.bottom - p.top : p.right - p.left;
  const float half = (vertical ? bounds.Height : bounds.Width) * imageScale * .5f;
  float& axis = vertical ? center.y : center.x;
  axis = half * 2 >= span ? span * .5f : std::clamp(axis, half, span - half);
}
// Vertical Taskbar can rotate the entire content grid, then counter-rotate
// individual icons. Measure relative to the unrotated XAML host in that case.
UIElement CoordinateRoot(FrameworkElement const& frame, bool vertical) {
  if (vertical) {
    auto parent = VisualTreeHelper::GetParent(frame);
    if (parent) {
      auto host = parent.try_as<UIElement>();
      if (host) return host;
    }
  }
  return frame;
}
// Only consider a native application icon, never badges or tray images.
Controls::Image FindIcon(DependencyObject const& element, int depth = 0,
                         bool inIcon = false) {
  auto f = element.try_as<FrameworkElement>();
  if (!f || depth > 5) return nullptr;
  auto name = f.Name();
  if (Contains(name,L"Badge") || Contains(name,L"Overlay")) return nullptr;
  inIcon = inIcon || name == L"Icon";
  if (inIcon) {
    if (auto image = f.try_as<Controls::Image>()) return image;
  }
  for (int i=0,n=VisualTreeHelper::GetChildrenCount(element);i<n;++i) {
    auto child = FindIcon(VisualTreeHelper::GetChild(element,i),depth+1,inIcon);
    if (child) return child;
  }
  return nullptr;
}
std::wstring ButtonId(const Button& b) {
  auto value=Automation::AutomationProperties::GetAutomationId(b.owner);
  return ParseButtonId(std::wstring_view(value));
}

// Keep XAML bitmaps on the owning thread. A worker result is usable only for
// the same button, Image and source which initiated this hover.
void StartIcon(Button& b, ULONGLONG now) noexcept {
  try {
    const auto id=ButtonId(b);
    if (id.empty()) return;
    auto image=FindIcon(b.content);
    if (!image) return;
    auto source=image.Source();
    if (!source) return;
    auto bitmap=source.try_as<Media::Imaging::BitmapSource>();
    if (!bitmap || bitmap.PixelWidth()<16 || bitmap.PixelWidth()>=48 ||
        bitmap.PixelWidth()!=bitmap.PixelHeight()) return;
    b.job=RequestIcon(id,now);
    if (b.job) {
      b.pendingImage=image;
      b.pendingSource=source;
    }
  } catch (...) { b.CancelIcon(); }
}

// T9Boost: an application can draw its own icon at run time, such as a counter. Only the same drawing may be replaced.
bool SameDrawing(Media::ImageSource const& source, const IconPixels& pixels) {
  auto shown = source.try_as<Writable>();
  if (!shown) return true;
  const int n = shown.PixelWidth();
  auto buffer = shown.PixelBuffer();
  if (n < 8 || n > IconPixels::side || shown.PixelHeight() != n || buffer.Length() < unsigned(n * n * 4)) return true;
  const unsigned char* bytes = buffer.data();
  constexpr int side = IconPixels::side;
  long long difference = 0;
  for (int y = 0; y < n; ++y)
    for (int x = 0; x < n; ++x) {
      const int left = x * side / n, right = std::max(left + 1, (x + 1) * side / n);
      const int top = y * side / n, bottom = std::max(top + 1, (y + 1) * side / n);
      for (int c = 0; c < 4; ++c) {
        int sum = 0;
        for (int v = top; v < bottom; ++v)
          for (int u = left; u < right; ++u) sum += pixels.data[(v * side + u) * 4 + c];
        difference += std::abs(sum / ((right - left) * (bottom - top)) - int(bytes[(y * n + x) * 4 + c]));
      }
    }
  return difference / (n * n * 4) < 36;
}
Writable Draw(const IconPixels& pixels) {
  Writable drawn(IconPixels::side, IconPixels::side);
  auto bytes = drawn.PixelBuffer();
  if (bytes.Length() < pixels.data.size()) return nullptr;
  std::memcpy(bytes.data(), pixels.data.data(), pixels.data.size());
  drawn.Invalidate();
  return drawn;
}

// T9Boost: at rest the shell shows a 16 to 32 px icon, often reduced without smoothing. The 48 px drawing used for the zoom now stays in the
// button, and XAML reduces it. Everything here belongs to the thread of the taskbar; nothing runs while the taskbar does not change.
constexpr wchar_t sharpClass[] = L"Windhawk_T9Nitidez";
constexpr UINT sharpStop = WM_APP + 1, sharpCheck = WM_APP + 2;
struct SharpIcon {
  weak_ref<Controls::Image> image;
  int64_t token{};
  std::wstring id;
  Media::ImageSource original{nullptr};
  Media::ImageSource kept{nullptr};
  Writable replacement{nullptr};
  bool provisional{};
  int swaps{}, misses{};
  ULONGLONG lastSwap{}, retryAt{};
  wchar_t state{L'?'};
};
struct Sharpener {
  const DWORD thread = GetCurrentThreadId();
  HWND window{};
  std::vector<weak_ref<FrameworkElement>> roots;
  std::vector<SharpIcon> icons;
  std::vector<std::pair<Job, Writable>> drawings;
  bool applying{};
  int tries{};
  ULONGLONG wait{};
  void Again(ULONGLONG ms) { wait = wait ? std::min(wait, ms) : ms; }
};
std::mutex sharpLock;
std::vector<Sharpener*> sharpeners;
Sharpener* FindSharpener(HWND window = nullptr) {
  std::lock_guard guard(sharpLock);
  for (auto s : sharpeners)
    if (s->thread == GetCurrentThreadId() && (!window || s->window == window)) return s;
  return nullptr;
}
void ScheduleSharpen(Sharpener& s, UINT wait = 60) {
  if (!stopping && useHD) SetTimer(s.window, 1, wait, nullptr);
}
void Release(Sharpener& s) noexcept {
  s.applying = true;
  for (auto& icon : s.icons) {
    try {
      auto image = icon.image.get();
      if (!image) continue;
      image.UnregisterPropertyChangedCallback(Controls::Image::SourceProperty(), icon.token);
      if (icon.replacement && image.Source() == icon.replacement) image.Source(icon.original);
    } catch (...) {}
  }
  s.icons.clear();
  s.drawings.clear();
  s.applying = false;
}
// A reading can fail for a while, as when the PC has just started and the shell does not know the application yet. It is tried again later,
// less and less often, and whenever the button changes.
constexpr ULONGLONG retryMs[] = {6000, 15000, 60000, 300000};
void ForgetIcon(const Job& job) {
  std::lock_guard guard(jobsLock);
  std::erase(jobs, job);
}
// The shell's reduced icon can have an almost black dot where the edge is translucent. Each one gets the color of the solid dots beside it.
Writable CleanEdges(Media::ImageSource const& source) {
  auto shown = source.try_as<Writable>();
  if (!shown) return nullptr;
  const int n = shown.PixelWidth();
  auto buffer = shown.PixelBuffer();
  if (n < 16 || n >= IconPixels::side || shown.PixelHeight() != n || buffer.Length() < unsigned(n * n * 4)) return nullptr;
  const unsigned char* from = buffer.data();
  std::vector<unsigned char> clean(from, from + n * n * 4);
  int fixed = 0;
  for (int y = 0; y < n; ++y)
    for (int x = 0; x < n; ++x) {
      const int at = (y * n + x) * 4, alpha = from[at + 3];
      if (alpha < 8 || alpha > 235) continue;
      int solid = 0, sum[3]{};
      bool open = x == 0 || y == 0 || x == n - 1 || y == n - 1;
      for (int v = std::max(0, y - 1); v <= std::min(n - 1, y + 1); ++v)
        for (int u = std::max(0, x - 1); u <= std::min(n - 1, x + 1); ++u) {
          const int beside = (v * n + u) * 4;
          if (from[beside + 3] < 8) open = true;
          if (from[beside + 3] < 200) continue;
          ++solid;
          for (int c = 0; c < 3; ++c) sum[c] += from[beside + c] * 255 / from[beside + 3];
        }
      if (!open || !solid) continue;
      int expected[3], want = 0, have = 0;
      for (int c = 0; c < 3; ++c) {
        expected[c] = std::min(alpha, sum[c] / solid * alpha / 255);
        want += expected[c];
        have += from[at + c];
      }
      if (have * 10 >= want * 6) continue;
      for (int c = 0; c < 3; ++c) clean[at + c] = static_cast<unsigned char>(expected[c]);
      ++fixed;
    }
  if (fixed < 3) return nullptr;
  Writable drawn(n, n);
  auto bytes = drawn.PixelBuffer();
  if (bytes.Length() < clean.size()) return nullptr;
  std::memcpy(bytes.data(), clean.data(), clean.size());
  drawn.Invalidate();
  return drawn;
}
void SharpenOne(Sharpener& s, const Button& b, ULONGLONG now) {
  const auto id = ButtonId(b);
  auto image = FindIcon(b.content);
  if (id.empty() || !image) return;
  auto prop = Controls::Image::SourceProperty();
  auto it = std::find_if(s.icons.begin(), s.icons.end(), [&](auto& i) { return i.image.get() == image; });
  if (it == s.icons.end()) {
    SharpIcon fresh;
    fresh.image = image;
    fresh.token = image.RegisterPropertyChangedCallback(prop, [](DependencyObject const&, DependencyProperty const&) {
      if (auto owner = FindSharpener(); owner && !owner->applying) {
        owner->tries = 0;
        ScheduleSharpen(*owner);
      }
    });
    s.icons.push_back(std::move(fresh));
    it = s.icons.end() - 1;
  }
  auto& icon = *it;
  auto shown = image.Source();
  auto bitmap = shown.try_as<Media::Imaging::BitmapSource>();
  if (!image.IsLoaded() || !shown || (bitmap && !bitmap.PixelWidth())) {
    icon.state = L'L';
    s.Again(100);
    return;
  }
  bool ours = icon.replacement && shown == icon.replacement;
  if (ours && icon.id == id && !icon.provisional) return;
  // Already large, or the drawing which the zoom is showing now. Keep what is known for when it leaves.
  if (!ours && bitmap && bitmap.PixelWidth() >= IconPixels::side) {
    icon.state = L'G';
    return;
  }
  if (ours && icon.id != id) {
    // The button now belongs to another application: give its own icon back.
    s.applying = true;
    image.Source(icon.original);
    s.applying = false;
    shown = icon.original;
    bitmap = shown.try_as<Media::Imaging::BitmapSource>();
    ours = false;
  }
  if (!ours) {
    icon.replacement = nullptr;
    icon.provisional = false;
  }
  auto source = ours ? icon.original : shown;
  if (icon.id != id || source != icon.kept) {
    if (icon.id != id) icon.swaps = 0;
    icon.id = id;
    icon.kept = nullptr;
    icon.misses = 0;
    icon.retryAt = 0;
  }
  if (icon.kept && now < icon.retryAt) {
    if (icon.misses <= int(std::size(retryMs))) s.Again(icon.retryAt - now + 50);
    return;
  }
  // An icon which keeps changing is drawn by the application. A change now and then is only the shell drawing the button again.
  if (now - icon.lastSwap > 10000) icon.swaps = 0;
  if (icon.swaps >= 6) {
    icon.state = L'W';
    s.Again(10100);
    return;
  }
  if (!bitmap || bitmap.PixelWidth() < 16 || bitmap.PixelWidth() != bitmap.PixelHeight() || image.GetBindingExpression(prop) ||
      image.ReadLocalValue(prop) != shown || image.Stretch() == Media::Stretch::None ||
      (!std::isfinite(image.Height()) && !std::isfinite(image.Width()))) {
    icon.state = L'X';
    return;
  }
  auto show = [&](Writable const& drawn, bool provisional) {
    if (!ours) {
      icon.original = source;
      ++icon.swaps;
      icon.lastSwap = now;
    }
    icon.replacement = drawn;
    icon.provisional = provisional;
    s.applying = true;
    image.Source(drawn);
    s.applying = false;
  };
  auto job = RequestIcon(id, now);
  if (!job || job->state.load() == IconState::Pending) {
    icon.state = L'L';
    s.Again(100);
    return;
  }
  const bool ready = job->state.load() == IconState::Ready;
  if (!ready || !SameDrawing(source, job->pixels)) {
    icon.state = ready ? L'D' : L'M';
    if (ready) ForgetIcon(job);
    icon.kept = source;
    icon.retryAt = now + retryMs[std::min<size_t>(icon.misses, std::size(retryMs) - 1)];
    if (++icon.misses <= int(std::size(retryMs))) s.Again(icon.retryAt - now + 50);
    if (!ours)
      if (auto clean = CleanEdges(source)) show(clean, true);
    return;
  }
  auto known = std::find_if(s.drawings.begin(), s.drawings.end(), [&](auto& d) { return d.first == job; });
  Writable drawn{nullptr};
  if (known != s.drawings.end()) drawn = known->second;
  else if ((drawn = Draw(job->pixels))) {
    if (s.drawings.size() >= 48) s.drawings.erase(s.drawings.begin());
    s.drawings.emplace_back(job, drawn);
  }
  if (!drawn) return;
  icon.kept = nullptr;
  icon.misses = 0;
  icon.state = L'S';
  show(drawn, false);
}
// The zoom has just read the drawing of this icon: use it at rest as well.
void ReadAgain(Controls::Image const& image) {
  auto s = FindSharpener();
  if (!s) return;
  for (auto& i : s->icons)
    if (i.image.get() == image) i.retryAt = 0;
}
void Collect(DependencyObject const& node, std::vector<Button>& out, int depth);
void Sharpen(Sharpener& s) noexcept {
  if (stopping || !useHD) return;
  int apps = 0, sharp = 0;
  std::wstring rest;
  s.wait = 0;
  const auto now = GetTickCount64();
  try {
    std::erase_if(s.icons, [](auto& i) { return !i.image.get(); });
    std::erase_if(s.roots, [](auto& r) { return !r.get(); });
    for (auto& weak : s.roots) {
      auto root = weak.get();
      if (!root) continue;
      std::vector<Button> buttons;
      Collect(root, buttons, 0);
      for (auto& b : buttons) {
        if (!b.app) continue;
        ++apps;
        try { SharpenOne(s, b, now); } catch (...) { s.applying = false; }
        const auto image = FindIcon(b.content);
        const auto it = std::find_if(s.icons.begin(), s.icons.end(), [&](auto& i) { return image && i.image.get() == image; });
        const wchar_t state = it == s.icons.end() ? L'?' : it->state;
        if (state == L'S') ++sharp;
        else if (rest.size() < 300) rest += std::wstring(L" ") + state + L"=" + ButtonId(b).substr(0, 60);
      }
    }
  } catch (...) { s.applying = false; }
  // Read by the tests of T9Boost: how many icons are sharp, and why the others are not.
  try { SetWindowTextW(s.window, (std::to_wstring(sharp) + L"/" + std::to_wstring(apps) + rest).c_str()); } catch (...) {}
  // A button which never finishes loading must not keep this running.
  if (s.wait > 100 || (s.wait && ++s.tries < 100)) ScheduleSharpen(s, UINT(s.wait));
  else if (s.wait) ScheduleSharpen(s, 60000), s.tries = 90;
}
LRESULT CALLBACK SharpWndProc(HWND w, UINT m, WPARAM wp, LPARAM lp) {
  auto s = FindSharpener(w);
  if (s && m == WM_TIMER && wp == 1) {
    KillTimer(w, 1);
    Sharpen(*s);
    return 0;
  }
  if (s && m == sharpCheck) {
    if (useHD) ScheduleSharpen(*s); else Release(*s);
    return 0;
  }
  if (s && m == sharpStop) {
    DestroyWindow(w);
    return 0;
  }
  if (s && m == WM_NCDESTROY) {
    {
      std::lock_guard guard(sharpLock);
      std::erase(sharpeners, s);
    }
    Release(*s);
    delete s;
  }
  return DefWindowProcW(w, m, wp, lp);
}
// Called with any element of the taskbar, on its thread.
void WatchIcons(FrameworkElement const& element) noexcept {
  if (stopping || !useHD || !wakeEvent) return;
  try {
    auto host = element.XamlRoot();
    auto root = host ? host.Content().try_as<FrameworkElement>() : nullptr;
    if (!root) return;
    auto s = FindSharpener();
    if (!s) {
      auto fresh = std::make_unique<Sharpener>();
      fresh->window = CreateWindowExW(0, sharpClass, L"", 0, 0, 0, 0, 0, HWND_MESSAGE, nullptr, Module(), nullptr);
      if (!fresh->window) return;
      {
        std::lock_guard guard(sharpLock);
        if (!stopping) {
          s = fresh.release();
          sharpeners.push_back(s);
        }
      }
      // Never under the lock: the window procedure takes it.
      if (!s) { DestroyWindow(fresh->window); return; }
    }
    if (std::none_of(s->roots.begin(), s->roots.end(), [&](auto& r) { return r.get() == root; })) s->roots.push_back(root);
    s->tries = 0;
    ScheduleSharpen(*s);
  } catch (...) {}
}
using UpdateVisualStatesFn = void(WINAPI*)(void*);
UpdateVisualStatesFn updateStatesOriginal;
void WINAPI UpdateStatesHook(void* self) {
  updateStatesOriginal(self);
  if (stopping || !useHD) return;
  FrameworkElement element{nullptr};
  // The implementation keeps its interfaces after three pointers.
  if (SUCCEEDED((reinterpret_cast<IUnknown*>(self) + 3)->QueryInterface(guid_of<FrameworkElement>(), put_abi(element))) && element)
    WatchIcons(element);
}

void ApplyIcon(Button& b, Session& s) noexcept {
  if (!b.job || b.job->state.load()==IconState::Pending) return;
  auto job=std::move(b.job);
  auto image=std::move(b.pendingImage);
  auto source=std::move(b.pendingSource);
  try {
    if (!useHD || job->state!=IconState::Ready || !image || !image.IsLoaded() ||
        ButtonId(b)!=job->id || FindIcon(b.content)!=image ||
        image.Source()!=source) return;
    auto prop=Controls::Image::SourceProperty();
    if (image.GetBindingExpression(prop) || image.ReadLocalValue(prop)!=source ||
        image.Stretch()==Media::Stretch::None ||
        (!std::isfinite(image.Height()) && !std::isfinite(image.Width()))) return;
    if (!SameDrawing(source, job->pixels)) return;
    Writable replacement{nullptr};
    for (const auto& item:s.bitmaps)
      if (item.first.lock()==job) { replacement=item.second; break; }
    if (!replacement) {
      replacement=Draw(job->pixels);
      if (!replacement) return;
      if (s.bitmaps.size()>=48) s.bitmaps.erase(s.bitmaps.begin());
      s.bitmaps.emplace_back(job,replacement);
    }
    b.appliedId=job->id;
    b.hd={image,source,replacement};
    image.Source(replacement);
    ReadAgain(image);
  } catch (...) { b.hd.Reset(); }
}

void Tick(Session& s) {
  POINT p{};
  RECT bar{};
  const auto now = GetTickCount64();
  if (s.lastTick && now - s.lastTick > 2000) s.invalidated = true;
  if (stopping || s.invalidated || !GetCursorPos(&p) ||
      !PanelAvailable(s.bar, bar) || !EqualRect(&bar, &s.barRect) ||
      !s.frame.IsLoaded()) {
    Idle(s);
    return;
  }
  auto root = s.frame.XamlRoot();
  if (!root || std::abs(root.RasterizationScale() - s.dpi) > 0.001) {
    Idle(s);
    return;
  }
  // Keep the tray entry timer responsive, but skip layout for a stationary gap.
  if (s.watchingTrayEntry && s.lastCursor.x==p.x && s.lastCursor.y==p.y &&
      PtInRect(&bar,p) && now-s.lastScan<350) {
    s.lastTick=now;
    return;
  }
  if (!s.lastScan || now - s.lastScan >= 350) {
    auto& next=s.scanBuffer;
    next.clear();
    Collect(root.Content(), next, 0);
    for (auto& b : next) {
      auto it =
          std::find_if(s.buttons.begin(), s.buttons.end(), [&](auto& old) {
            return old.owner == b.owner && old.content == b.content;
          });
      if (it != s.buttons.end() && it->native == b.native) {
        // Explorer may recycle the same XAML button during a long hover.
        if (it->hd.image || it->job) {
          try {
            if (ButtonId(b)!=(it->job ? it->job->id : it->appliedId)) continue;
          } catch (...) { continue; }
        }
        const bool notification = b.notificationIcon;
        b = std::move(*it);
        b.notificationIcon = notification;
        b.angleKnown = false;
        it->hidden = false;
      }
    }
    for (auto& old : s.buttons) Restore(old, s);
    s.buttons.swap(next);
    next.clear();
    s.lastScan = now;
  }
  MONITORINFO mi{}; mi.cbSize=sizeof(mi);
  if (!GetMonitorInfoW(MonitorFromWindow(s.bar, MONITOR_DEFAULTTONEAREST),
                       &mi)) {
    Idle(s);
    return;
  }
  const int peak = maxPercent.load();
  const bool visible = IsWindowVisible(s.window);
  auto layout = Geometry(bar, mi.rcMonitor, peak, s.dpi,
                         visible ? s.overlayDepth : 0);
  const auto& popup = layout.popup;
  const bool vertical = layout.vertical;
  const float cursor = vertical ? p.y : p.x;
  const float easing =
      1 - std::exp(-24.f * (s.lastStep ? std::clamp(SinceStep(s), .001f, .05f) : .008f));
  LARGE_INTEGER step{};
  QueryPerformanceCounter(&step);
  s.lastStep = step.QuadPart;
  s.lastTick = now;
  auto content = CoordinateRoot(s.frame, vertical);
  auto& entries=s.entries;
  entries.clear();
  entries.reserve(s.buttons.size());
  bool overButton = false;
  for (auto& b : s.buttons) {
    Rect r{};
    if (b.content.IsLoaded() && b.owner.Visibility() == Visibility::Visible) {
      auto transform = b.content.TransformToVisual(content);
      if (vertical && !b.angleKnown) {
        auto a = transform.TransformPoint({0, 0});
        auto z = transform.TransformPoint({1, 0});
        const float angle = std::abs(z.Y - a.Y) > std::abs(z.X - a.X)
                                ? (z.Y > a.Y ? 90.f : -90.f) : 0.f;
        if (angle != b.angle) b.lastScale = 0;
        b.angle = angle;
        b.angleKnown = true;
      }
      r = transform.TransformBounds(
          {0, 0, float(b.content.ActualWidth()),
           float(b.content.ActualHeight())});
    }
    r.X = r.X * s.dpi + s.rootOrigin.x;
    r.Y = r.Y * s.dpi + s.rootOrigin.y;
    r.Width *= s.dpi;
    r.Height *= s.dpi;
    // An input packet queued before a display switch may still refer to
    // the old desktop coordinates. Never hide a button for an off-bar copy.
    const float centerX = r.X + r.Width * .5f;
    const float centerY = r.Y + r.Height * .5f;
    if (centerX < bar.left || centerX >= bar.right ||
        centerY < bar.top || centerY >= bar.bottom)
      r = {};
    float d = std::abs(cursor - (vertical ? centerY : centerX));
    if (r.Width > 0 && r.Height > 0) {
      if (d <= (vertical ? r.Height : r.Width) / 2 + 2)
        overButton = true;
      else if (b.trayButton && !overButton) {
        // The clock and quick-settings hit targets include padding
        // outside the template child that we mirror.
        const auto hit = b.owner.TransformToVisual(content).TransformBounds(
            {0, 0, float(b.owner.ActualWidth()),
             float(b.owner.ActualHeight())});
        const float start = vertical ? s.rootOrigin.y + hit.Y * s.dpi
                                     : s.rootOrigin.x + hit.X * s.dpi;
        const float length = (vertical ? hit.Height : hit.Width) * s.dpi;
        if (cursor >= start && cursor < start + length) overButton = true;
      }
    }
    entries.push_back({r, d});
  }
  const bool inside = PtInRect(&bar, p);
  if (inside && GetAncestor(WindowFromPoint(p), GA_ROOT) != s.bar) {
    Idle(s);
    return;
  }
  overButton = overButton && inside;
  if (!overButton &&
      std::none_of(s.buttons.begin(), s.buttons.end(),
                   [](const Button& b) { return bool(b.copy); })) {
    // The entry event may land in a gap. Tray children can consume all
    // subsequent movement, so keep tracking until the pointer leaves.
    if (inside && systemButtons && trayButtons) {
      s.lastCursor=p;
      if (!s.watchingTrayEntry) {
        s.settled = false;
        ShowWindow(s.window, SW_HIDE);
        s.watchingTrayEntry = SetTimer(s.window, 1, 32, nullptr) != 0;
        if (!s.watchingTrayEntry) Idle(s);
      }
    } else
      Idle(s);
    return;
  }
  if (s.watchingTrayEntry) {
    s.watchingTrayEntry = false;
    if (!SetTimer(s.window, 1, stepMs, nullptr)) {
      Idle(s);
      return;
    }
  }
  // The shell can raise its topmost taskbar after a fullscreen switch
  // without clearing WS_VISIBLE on our popup.
  if (!visible || s.overlayDepth != layout.depth ||
      !AboveTaskbar(s.window, s.bar)) {
    if (!SetWindowPos(s.window, HWND_TOPMOST, popup.left, popup.top,
                      popup.right - popup.left, popup.bottom - popup.top,
                      SWP_NOACTIVATE | SWP_SHOWWINDOW) ||
        !AboveTaskbar(s.window, s.bar)) {
      s.invalidated = true;
      Idle(s);
      return;
    }
    s.overlayDepth = layout.depth;
    for (auto& b : s.buttons) b.lastScale = 0;
  }
  DWORD cloaked{};
  if (SUCCEEDED(DwmGetWindowAttribute(s.window, DWMWA_CLOAKED, &cloaked,
                                      sizeof(cloaked))) &&
      cloaked) {
    s.invalidated = true;
    Idle(s);
    return;
  }
  bool needsCommit = false;
  bool settled = overButton;
  const float radius=float(radiusPx.load());
  const bool scaling=magnify.load();
  const bool scaleNotifications=enlargeNotificationIcons.load();
  for (size_t i = 0; i < s.buttons.size(); ++i) {
    auto& b = s.buttons[i];
    auto [r, d] = entries[i];
    const float u = std::min(1.f, d / radius);
    const float target =
        overButton
            ? 1 + (peak * .01f - 1) * (.5f + .5f * std::cos(u * 3.14159265f))
            : 1;
    b.scale += (target - b.scale) * easing;
    if (std::abs(target - b.scale) < .0005f) b.scale = target;
    if (r.Width <= 0 || r.Height <= 0) {
      Restore(b, s);
      continue;
    }
    const bool resting = target <= 1.001f && b.scale <= 1.002f;
    if (resting && b.preparingSince) {
      Restore(b, s);
      continue;
    }
    if (resting && !b.copy) continue;
    if (resting) b.scale = 1;
    if (resting || b.scale != target || !b.copy || b.preparingSince ||
        !b.hidden)
      settled = false;
    const bool zoom = scaling && (!b.notificationIcon || scaleNotifications);
    if (!b.copy) {
      b.direct = b.app && zoom && useHD && !s.directFailed;
      if (b.direct) StartIcon(b,now);
      b.originalOpacity = b.native.Opacity();
      if (b.app) {
        auto animations = b.native.ImplicitAnimations();
        b.appOpacityAnimation = animations && animations.HasKey(L"Opacity");
      }
      if (b.originalOpacity <= 0) { Restore(b,s); continue; }
      auto visual = ElementCompositionPreview::GetElementVisual(b.content);
      if (b.direct) {
        try {
          b.copy=s.compositor.CreateRedirectVisual(visual);
          b.direct=true;
        } catch (...) { b.CancelIcon(); b.hd.Reset(); s.directFailed=true; b.direct=false; }
      }
      if (!b.copy) {
        b.surface = s.compositor.CreateVisualSurface();
        b.surface.SourceVisual(visual);
        auto sprite=s.compositor.CreateSpriteVisual();
        sprite.Brush(s.compositor.CreateSurfaceBrush(b.surface));
        b.copy=sprite;
      }

      b.copy.Opacity((b.systemButton || b.appOpacityAnimation) ? 0.f : b.originalOpacity);
      s.scene.Children().InsertAtTop(b.copy);
      b.preparingSince = now;
      needsCommit = true;
    } else if (b.preparingSince && b.prepared) {
      const auto status = b.prepared.Status();
      if (status == Windows::Foundation::AsyncStatus::Completed) {
        b.preparingSince = 0;
        b.prepared = nullptr;
      } else if (status != Windows::Foundation::AsyncStatus::Started ||
                 now - b.preparingSince > 500) {
        s.invalidated = true;
        Idle(s);
        return;
      }
    }
    if (b.direct && !resting && b.job) ApplyIcon(b,s);
    // Stage the live visual at native size while the original is visible.
    if (b.preparingSince) b.scale = 1;
    const float imageScale = zoom ? b.scale : 1;
    if (b.lastScale != b.scale || b.lastBounds != r || b.lastZoom != zoom) {
      const bool resized = !b.lastScale || b.lastBounds.Width!=r.Width ||
                           b.lastBounds.Height!=r.Height;
      if (resized && b.hidden) {
        b.copy.ImplicitAnimations(nullptr);
        b.copy.StopAnimation(L"Offset");
        b.copy.StopAnimation(L"Scale");
      }
      if (b.direct) {
        const float w=(b.angle ? r.Height : r.Width)/s.dpi;
        const float h=(b.angle ? r.Width : r.Height)/s.dpi;
        const auto center=Position(layout,r.X+r.Width*.5f,r.Y+r.Height*.5f,b.scale);
        if (resized) {
          b.copy.Size({w,h});
          b.copy.CenterPoint({w*.5f,h*.5f,0});
          b.copy.RotationAngleInDegrees(b.angle);
        }
        b.copy.Scale({imageScale*s.dpi,imageScale*s.dpi,1});
        b.copy.Offset({center.x-w*.5f,center.y-h*.5f,0});
      } else {
      // A badge or a pressed-state effect may extend beyond the
      // template's layout rectangle. Sample a transparent gutter too.
      constexpr float gutter = 4;
      const float pad = gutter * s.dpi;
      if (resized) {
        b.surface.SourceOffset({-gutter, -gutter});
        b.surface.SourceSize({float(b.content.ActualWidth()) + 2 * gutter,
                              float(b.content.ActualHeight()) + 2 * gutter});
      }
      const float width = (b.angle ? r.Height : r.Width) + 2 * pad;
      const float height = (b.angle ? r.Width : r.Height) + 2 * pad;
      if (resized) b.copy.Size({width, height});
      b.copy.Scale({imageScale, imageScale, 1});
      auto center = Position(layout, r.X + r.Width * .5f, r.Y + r.Height * .5f, b.scale);
      if (b.trayButton) FitTrayCenter(center, layout, r, imageScale);
      float x = center.x - width * .5f * imageScale;
      float y = center.y - height * .5f * imageScale;
      if (vertical) {
        if (resized) {
          b.copy.RotationAngleInDegrees(b.angle);
          b.copy.CenterPoint({width * .5f, height * .5f, 0});
        }
        x = center.x - width * .5f;
        y = center.y - height * .5f;
      }
      b.copy.Offset({zoom ? x : std::round(x), zoom ? y : std::round(y), 0});
      }
      if (resized && b.hidden) b.copy.ImplicitAnimations(Glide(s));
      b.lastScale = b.scale;
      b.lastBounds = r;
      b.lastZoom = zoom;
    }
    // Only the ancestor is transparent. The sampled subtree stays live.
    if (!resting) b.restingSince = 0;
    if (resting) {
      // The last slide has to end before the handoff.
      if (!b.restingSince) b.restingSince = now;
      if (now - b.restingSince >= 2 * glideMs) ReturnToNative(b, s, now);
    } else if (!b.hidden && !b.preparingSince) {
      b.restoreCommit = nullptr;
      b.fadeStart = 0;
      if (b.trayButton) b.copy.Opacity(b.originalOpacity);
      b.hidden = true;
      if (b.app) SetAppOpacity(b.native, 0.f);
      else b.native.Opacity(0);
      if (!b.trayButton) b.copy.Opacity(b.originalOpacity);
      b.copy.ImplicitAnimations(Glide(s));
    }
  }
  // Keep checking live layout, but slow down when the wave is stationary.
  s.lastCursor = p;
  if (s.settled != settled) {
    if (!SetTimer(s.window, 1, settled ? 64 : stepMs, nullptr)) {
      Idle(s);
      return;
    }
    s.settled = settled;
  }
  if (needsCommit) {
    auto commit = s.compositor.RequestCommitAsync();
    for (auto& b : s.buttons)
      if (b.preparingSince && !b.prepared) b.prepared = commit;
  }
}
constexpr UINT closeOverlay = WM_APP + 91;
void PointerInput(IUnknown* self, IUnknown* event, bool tray = false,
                  HWND expectedBar = nullptr);
LRESULT CALLBACK OverlayWndProc(HWND w, UINT m, WPARAM wp, LPARAM lp) {
  if (m == WM_NCHITTEST) return HTTRANSPARENT;
  if (m == WM_MOUSEACTIVATE) return MA_NOACTIVATE;
  if (m == WM_ERASEBKGND) return 1;
  auto session = FindSession(w);
  if (m == WM_TIMER && wp == 3 && session && session->window==w) {
    if (session->lastTick) { KillTimer(w,3); return 0; }
    if (GetTickCount64()-session->idleSince >= 120000) {
      KillTimer(w,3);
      DestroyWindow(w);
    }
    return 0;
  }
  if (m == closeOverlay+1 && session && session->window==w) {
    // Apply changes on the owner thread. Keep unrelated visuals and caches.
    if (wp & 1) {
      for (auto& b:session->buttons) if (b.app) Restore(b,*session);
      session->directFailed=false;
      if (!useHD) session->bitmaps.clear();
    }
    if (wp & 4) session->lastScan=0;
    return 0;
  }
  if (m == closeOverlay && stopping && session && session->window == w) {
    DestroyWindow(w);
    return 0;
  }
  if ((m == WM_DISPLAYCHANGE || m == WM_DWMCOMPOSITIONCHANGED ||
       m == WM_DPICHANGED) &&
      session && session->window == w)
    session->invalidated = true;
  // Retry a missed tray entry briefly, only while still over the taskbar.
  if (m == WM_TIMER && wp == 2 && session && session->window == w) {
    if (stopping || !systemButtons || !trayButtons || session->lastTick) {
      KillTimer(w, 2);
      return 0;
    }
    POINT p{};
    RECT current{};
    if (GetCursorPos(&p) && GetWindowRect(session->bar, &current) &&
        PtInRect(&current, p) &&
        GetAncestor(WindowFromPoint(p), GA_ROOT) == session->bar &&
        GetTickCount64() - session->idleSince < 500) {
      // Pin the root: resuming after fullscreen may recreate this HWND.
      auto frame = session->frame;
      PointerInput(get_unknown(frame), nullptr, true, session->bar);
    } else {
      KillTimer(w, 2);
    }
    return 0;
  }
  if (m == WM_TIMER && wp == 1 && session && session->window == w &&
      session->lastTick) {
    try {
      Tick(*session);
    } catch (...) {
      session->invalidated = true;
      Idle(*session);
    }
    return 0;
  }
  if (m == WM_NCDESTROY && session && session->window == w) {
    {
      std::lock_guard guard(windowLock);
      std::erase(sessions, session);
    }
    for (auto& b : session->buttons) Restore(b, *session);
    delete session;
  }
  return DefWindowProcW(w, m, wp, lp);
}

using MovedFn = HRESULT(WINAPI*)(IUnknown*, IUnknown*);
MovedFn TaskbarFrame_OnPointerMoved_Original, frameEnteredOriginal,
    trayEnteredOriginal, trayMovedOriginal;
MovedFn iconEnteredOriginal, omniEnteredOriginal;
void PointerInput(IUnknown* self, IUnknown* event, bool tray, HWND expectedBar) {
  if (stopping) return;
  Session* session = nullptr;
  try {
    POINT p{};
    RECT rect{};
    if (!GetCursorPos(&p)) return;
    HWND hit = WindowFromPoint(p);
    HWND bar = GetAncestor(hit, GA_ROOT);
    if ((expectedBar && expectedBar != bar) || !IsTaskbar(bar) ||
        !PanelAvailable(bar, rect) || !PtInRect(&rect, p))
      return;
    session = FindSession(bar);
    if (tray && session && session->lastTick && !session->settled) return;
    if (session && session->settled &&
        (session->lastCursor.x != p.x || session->lastCursor.y != p.y)) {
      if (SetTimer(session->window, 1, stepMs, nullptr)) session->settled = false;
    }
    FrameworkElement frame{nullptr};
    if (FAILED(
            self->QueryInterface(guid_of<FrameworkElement>(), put_abi(frame))))
      return;
    auto root = frame.XamlRoot();
    if (!root) return;
    // Both the taskbar and its tray extension drive the same session.
    frame = root.Content().try_as<FrameworkElement>();
    if (!frame || !frame.IsLoaded()) return;
    // A delayed event may arrive after the cursor crossed to another bar.
    if (!session || session->frame != frame) {
      std::lock_guard guard(windowLock);
      for (auto other : sessions)
        if (other->thread == GetCurrentThreadId() && other->bar != bar &&
            get_abi(other->frame) == get_abi(frame))
          return;
    }
    const float dpi = float(root.RasterizationScale());
    const bool cachedOrigin = session && !session->invalidated &&
                              session->frame == frame &&
                              EqualRect(&rect, &session->barRect) &&
                              session->dpi == dpi;
    POINT origin = cachedOrigin ? session->rootOrigin : POINT{};
    const auto now = GetTickCount64();
    const bool restart =
        session && (session->invalidated || session->dpi != dpi ||
                    session->frame != frame ||
                    (session->lastTick && !EqualRect(&rect, &session->barRect)) ||
                    (session->lastTick && now - session->lastTick > 2000));
    // Prefer the XAML island origin. Keep the last good value for delayed input.
    bool located = cachedOrigin && (!event || session->lastTick ||
        (session->idleSince && now-session->idleSince<=2000));
    if (event && (!session || !session->lastTick || restart)) {
      Input::PointerRoutedEventArgs args{nullptr};
      check_hresult(event->QueryInterface(
          guid_of<Input::PointerRoutedEventArgs>(), put_abi(args)));
      auto point = args.GetCurrentPoint(CoordinateRoot(frame, Vertical(rect)));
      auto pt = point.Position();
      POINTER_INFO packet{};
      const bool matched = GetPointerInfo(point.PointerId(), &packet) &&
                           packet.frameId == point.FrameId();
      if (matched && !PtInRect(&rect, packet.ptPixelLocation)) return;
      if (matched || !located) {
        const auto screen = matched ? packet.ptPixelLocation : p;
        origin = {screen.x - LONG(std::lround(pt.X * dpi)),
                  screen.y - LONG(std::lround(pt.Y * dpi))};
        located = true;
      }
    }
    if (restart) {
      if (!DestroyWindow(session->window)) return;
      session = nullptr;
    }
    if (!session) {
      if (stopping) return;
      auto comp =
          ElementCompositionPreview::GetElementVisual(frame).Compositor();
      auto s = std::make_unique<Session>();
      s->compositor = comp;
      s->frame = frame;
      s->bar = bar;
      s->scene = comp.CreateContainerVisual();
      com_ptr<DesktopInterop> interop;
      check_hresult(
          get_unknown(comp)->QueryInterface(desktopIID, interop.put_void()));
      HWND w = CreateWindowExW(WS_EX_LAYERED | WS_EX_TRANSPARENT |
                                   WS_EX_NOREDIRECTIONBITMAP |
                                   WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW,
                               className, L"", WS_POPUP | WS_DISABLED,
                               rect.left, rect.top, 0,
                               0, bar, nullptr, Module(), nullptr);
      if (!w) return;
      try {
        check_bool(SetLayeredWindowAttributes(w, 0, 255, LWA_ALPHA));
        check_hresult(
            interop->CreateDesktopWindowTarget(w, TRUE, put_abi(s->target)));
        s->target.Root(s->scene);
        s->window = w;
        if (!Publish(s.get())) {
          DestroyWindow(w);
          return;
        }
        session = s.release();
      } catch (...) {
        DestroyWindow(w);
        throw;
      }
    }
    if (!session->lastTick || !EqualRect(&rect, &session->barRect)) {
      // A fast mouse can be several buttons ahead of the routed packet.
      // Prefer the island's client origin if its size matches XamlRoot.
      const auto size = root.Size();
      for (HWND child = hit; child; child = GetParent(child)) {
        RECT client{};
        POINT corner{};
        if (GetClientRect(child, &client) &&
            std::abs(client.right - std::lround(size.Width * dpi)) <= 1 &&
            std::abs(client.bottom - std::lround(size.Height * dpi)) <= 1 &&
            ClientToScreen(child, &corner)) {
          origin = corner;
          located = true;
          break;
        }
        if (child == bar) break;
      }
      if (!located) {
        Idle(*session);
        return;
      }
      session->rootOrigin = origin;
      session->dpi = dpi;
      session->barRect = rect;
      KillTimer(session->window, 2);
      KillTimer(session->window, 3);
      WatchIcons(frame);
      if (SetTimer(session->window, 1, stepMs, nullptr)) Tick(*session);
    } else if (!session->settled && !session->watchingTrayEntry &&
               SinceStep(*session) >= .007f) {
      // Follow the pointer as soon as it moves, not only on the next timer.
      Tick(*session);
    }
  } catch (...) {
    if (session) {
      session->invalidated = true;
      Idle(*session);
    }
    static std::atomic<bool> logged{false};
    if (!logged.exchange(true))
      Wh_Log(L"Cannot attach live taskbar visual: %08X",
             unsigned(to_hresult()));
  }
}
HRESULT WINAPI TaskbarFrame_OnPointerMoved_Hook(IUnknown* self,
                                                IUnknown* event) {
  const HRESULT result = TaskbarFrame_OnPointerMoved_Original(self, event);
  if (SUCCEEDED(result)) PointerInput(self, event);
  return result;
}
template <MovedFn* Next>
HRESULT WINAPI TrayInput(IUnknown* self, IUnknown* event) {
  const HRESULT result = (*Next)(self, event);
  if (SUCCEEDED(result) && systemButtons && trayButtons)
    PointerInput(self, event, true);
  return result;
}
// Older taskbar builds keep the tray classes in the view module.
// Follow the module split used by Windhawk's Taskbar on Top.
HMODULE ViewModule() {
  HMODULE view = GetModuleHandleW(L"Taskbar.View.dll");
  return view ? view : GetModuleHandleW(L"ExplorerExtensions.dll");
}

bool HostsTray(HMODULE view) {
  if (view == GetModuleHandleW(L"ExplorerExtensions.dll")) return true;
  HRSRC resource =
      FindResourceW(view, MAKEINTRESOURCEW(VS_VERSION_INFO), RT_VERSION);
  if (!resource) return false;
  HGLOBAL data = LoadResource(view, resource);
  void* block = data ? LockResource(data) : nullptr;
  void* value = nullptr;
  UINT length = 0;
  if (!block || !VerQueryValueW(block, L"\\", &value, &length) ||
      length < sizeof(VS_FIXEDFILEINFO))
    return false;
  auto info = static_cast<const VS_FIXEDFILEINFO*>(value);
  WORD major = HIWORD(info->dwFileVersionMS);
  return major && major < 2604;
}

bool HookTaskbarModule(HMODULE module, bool includeView, bool includeTray) {
  // Taskbar.View.dll, ExplorerExtensions.dll
  WindhawkUtils::SYMBOL_HOOK viewHooks[] = {
      {{LR"(public: virtual int __cdecl winrt::impl::produce<struct winrt::Taskbar::implementation::TaskbarFrame,struct winrt::Windows::UI::Xaml::Controls::IControlOverrides>::OnPointerMoved(void *))"},
       &TaskbarFrame_OnPointerMoved_Original,
       TaskbarFrame_OnPointerMoved_Hook},
      {{LR"(public: virtual int __cdecl winrt::impl::produce<struct winrt::Taskbar::implementation::TaskbarFrame,struct winrt::Windows::UI::Xaml::Controls::IControlOverrides>::OnPointerEntered(void *))"},
       &frameEnteredOriginal,
       TrayInput<&frameEnteredOriginal>,
       true},
      {{LR"(public: virtual int __cdecl winrt::impl::produce<struct winrt::Taskbar::implementation::TaskbarExtensionElement,struct winrt::Windows::UI::Xaml::Controls::IControlOverrides>::OnPointerEntered(void *))"},
       &trayEnteredOriginal,
       TrayInput<&trayEnteredOriginal>,
       true},
      {{LR"(public: virtual int __cdecl winrt::impl::produce<struct winrt::Taskbar::implementation::TaskbarExtensionElement,struct winrt::Windows::UI::Xaml::Controls::IControlOverrides>::OnPointerMoved(void *))"},
       &trayMovedOriginal,
       TrayInput<&trayMovedOriginal>,
       true},
      {{LR"(private: void __cdecl winrt::Taskbar::implementation::TaskListButton::UpdateVisualStates(void))"},
       &updateStatesOriginal,
       UpdateStatesHook,
       true}};

  // SystemTray.dll, Taskbar.View.dll, ExplorerExtensions.dll
  WindhawkUtils::SYMBOL_HOOK trayHooks[] = {
      {{LR"(public: virtual int __cdecl winrt::impl::produce<struct winrt::SystemTray::implementation::IconView,struct winrt::Windows::UI::Xaml::Controls::IControlOverrides>::OnPointerEntered(void *))"},
       &iconEnteredOriginal,
       TrayInput<&iconEnteredOriginal>,
       true},
      {{LR"(public: virtual int __cdecl winrt::impl::produce<struct winrt::SystemTray::implementation::OmniButton,struct winrt::Windows::UI::Xaml::Controls::IControlOverrides>::OnPointerEntered(void *))"},
       &omniEnteredOriginal,
       TrayInput<&omniEnteredOriginal>,
       true}};

  // HookSymbols caches one set of symbols per DLL. Submit both groups
  // together when they are provided by the same image.
  using COMBINED_SH = WindhawkUtils::SYMBOL_HOOK;
  COMBINED_SH batch[ARRAYSIZE(viewHooks) + ARRAYSIZE(trayHooks)];
  size_t count = 0;
  if (includeView) {
    for (auto& hook : viewHooks) batch[count++] = std::move(hook);
  }
  if (includeTray) {
    for (auto& hook : trayHooks) batch[count++] = std::move(hook);
  }
  return WindhawkUtils::HookSymbols(module, batch, count);
}

// One resolver per group. Never attempt a second hook over a partially
// installed hook. Retry only on a later relevant DLL load, with a cooldown.
struct HookGroup {
  enum State { vacant, resolving, installed, failed };
  std::atomic<State> state{vacant};
  std::atomic<ULONGLONG> retryAfter{};
  bool Available() const {
    auto v=state.load();
    return v==vacant || (v==failed && GetTickCount64()>=retryAfter.load());
  }
  bool Claim() {
    auto v=state.load();
    if (v!=vacant && !(v==failed && GetTickCount64()>=retryAfter.load())) return false;
    return state.compare_exchange_strong(v,resolving);
  }
  void Finish(bool success,bool partial) {
    if (!success) retryAfter=partial ? ~ULONGLONG(0) : GetTickCount64()+5000;
    state=success ? installed : failed;
  }
};
HookGroup viewGroup,trayGroup;
decltype(&LoadLibraryExW) LoadLibraryExW_Original;

bool ModulesClaimed() {
  return viewGroup.state==HookGroup::installed && trayGroup.state==HookGroup::installed;
}

// Claim each group before resolving symbols, which can itself load DLLs.
// Check once during initialization, once after hooks activate, and on late
// loads.
bool InstallAvailableHooks(bool applyNow) {
  if (stopping || ModulesClaimed()) return true;
  HMODULE view = ViewModule();
  HMODULE tray = GetModuleHandleW(L"SystemTray.dll");
  if (!tray && view && trayGroup.Available()) {
    tray = HostsTray(view) ? view : GetModuleHandleW(L"ExplorerExtensions.dll");
  }

  bool pending = false;
  if (view && viewGroup.Claim()) {
    bool inlineTray = tray == view && trayGroup.Claim();
    bool result=HookTaskbarModule(view,true,inlineTray);
    bool partial=!result && (TaskbarFrame_OnPointerMoved_Original || frameEnteredOriginal ||
          trayEnteredOriginal || trayMovedOriginal ||
          (inlineTray && (iconEnteredOriginal || omniEnteredOriginal)));
    viewGroup.Finish(result,partial);
    if(inlineTray) trayGroup.Finish(result,partial);
    if(!result) {
      Wh_Log(L"TaskbarFrame pointer handler unavailable");
      return false;
    }
    pending=true;
  }
  if(tray && tray!=view && trayGroup.Claim()) {
    bool result=HookTaskbarModule(tray,false,true);
    trayGroup.Finish(result,!result && (iconEnteredOriginal || omniEnteredOriginal));
    if(result) pending=true;
    else Wh_Log(L"Tray pointer handlers unavailable");
  }
  if (applyNow && pending && !stopping) Wh_ApplyHookOperations();
  return true;
}

HMODULE WINAPI LoadLibraryExW_Hook(LPCWSTR path, HANDLE file, DWORD flags) {
  HMODULE loaded = LoadLibraryExW_Original(path, file, flags);
  if (!loaded || stopping || ModulesClaimed() ||
      (flags & (LOAD_LIBRARY_AS_DATAFILE | LOAD_LIBRARY_AS_DATAFILE_EXCLUSIVE |
                LOAD_LIBRARY_AS_IMAGE_RESOURCE | DONT_RESOLVE_DLL_REFERENCES)))
    return loaded;

  DWORD error = GetLastError();
  if ((viewGroup.Available() && loaded == ViewModule()) ||
      (trayGroup.Available() &&
       (loaded == GetModuleHandleW(L"SystemTray.dll") ||
        loaded == GetModuleHandleW(L"ExplorerExtensions.dll")))) {
    InstallAvailableHooks(true);
  }
  SetLastError(error);
  return loaded;
}

bool InitializeHooks() {
  if (!InstallAvailableHooks(false)) return false;
  if (ModulesClaimed()) return true;
  HMODULE kernelBase = GetModuleHandleW(L"kernelbase.dll");
  auto load = kernelBase ? reinterpret_cast<decltype(&LoadLibraryExW)>(
                               GetProcAddress(kernelBase, "LoadLibraryExW"))
                         : nullptr;
  return load && WindhawkUtils::SetFunctionHook(load, LoadLibraryExW_Hook,
                                                &LoadLibraryExW_Original);
}

void Settings() {
  maxPercent = std::clamp(Wh_GetIntSetting(L"maxScale"), 100, 300);
  radiusPx = std::clamp(Wh_GetIntSetting(L"effectRadius"), 1, 1000);
  systemButtons = Wh_GetIntSetting(L"animateSystemButtons") != 0;
  trayButtons = Wh_GetIntSetting(L"animateTray") != 0;
  enlargeNotificationIcons = Wh_GetIntSetting(L"enlargeNotificationIcons") != 0;
  magnify = Wh_GetIntSetting(L"magnify") != 0;
  useHD = magnify && Wh_GetIntSetting(L"hdAppIcons") != 0;
}
}  // namespace
BOOL Wh_ModInit() {
  Settings();
  WNDCLASSW wc{};
  wc.lpfnWndProc = OverlayWndProc;
  wc.hInstance = Module();
  wc.lpszClassName = className;
  if (!RegisterClassW(&wc)) return FALSE;
  wc.lpfnWndProc = SharpWndProc;
  wc.lpszClassName = sharpClass;
  if (!RegisterClassW(&wc)) {
    UnregisterClassW(className, Module());
    return FALSE;
  }
  if (InitializeHooks()) {
    wakeEvent=CreateEventW(nullptr,FALSE,FALSE,nullptr);
    return TRUE;
  }
  UnregisterClassW(className, Module());
  UnregisterClassW(sharpClass, Module());
  return FALSE;
}
void Wh_ModAfterInit() {
  if (wakeEvent) iconThread=CreateThread(nullptr,0,InitIcons,nullptr,0,nullptr);
  // A DLL may have loaded between the initial scan and hook activation.
  InstallAvailableHooks(true);
}
void Wh_ModSettingsChanged() {
  const bool hd=useHD, zoom=magnify, tray=trayButtons, system=systemButtons;
  Settings();
  unsigned changed=0;
  if (hd!=useHD || zoom!=magnify) changed|=1;
  if (system!=systemButtons || tray!=trayButtons) changed|=4;
  if (hd!=useHD && wakeEvent) SetEvent(wakeEvent);
  if (changed & 1) {
    std::lock_guard guard(sharpLock);
    for (auto s : sharpeners) PostMessageW(s->window, sharpCheck, 0, 0);
  }
  if (!changed) return;
  std::lock_guard guard(windowLock);
  for (auto s:sessions) PostMessageW(s->window,closeOverlay+1,changed,0);
}
void Wh_ModBeforeUninit() {
  stopping = true;
  if (wakeEvent) SetEvent(wakeEvent);
  std::vector<HWND> windows;
  {
    std::lock_guard guard(windowLock);
    for (auto s : sessions) windows.push_back(s->window);
  }
  std::vector<HWND> watchers;
  {
    std::lock_guard guard(sharpLock);
    for (auto s : sharpeners) watchers.push_back(s->window);
  }
  for (HWND w : watchers) SendMessageW(w, sharpStop, 0, 0);
  for (HWND w : windows)
    if (GetClassLongPtrW(w, GCLP_WNDPROC) == ULONG_PTR(OverlayWndProc))
      {
        auto start=GetTickCount64();
        SendMessageW(w, closeOverlay, 0, 0);
        if(GetTickCount64()-start>500) Wh_Log(L"Slow overlay shutdown");
      }
}
void Wh_ModUninit() {
  if (iconThread) {
    if (WaitForSingleObject(iconThread, 1500)==WAIT_TIMEOUT) {
      Wh_Log(L"Waiting for pending Shell icon operation to finish");
      WaitForSingleObject(iconThread, INFINITE);
    }
    CloseHandle(iconThread);
  }
  if (wakeEvent) CloseHandle(wakeEvent);
  UnregisterClassW(className, Module());
  UnregisterClassW(sharpClass, Module());
}
