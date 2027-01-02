// 생각공작소 근태 데스크톱 위젯 — 껍데기(2026-07-30)
//
// 이 exe가 하는 일은 **창 관리와 세션 보관뿐**이다. 보이는 것은 전부 Pages에서 온다
//   → 화면·문구·계산을 고칠 땐 `attend/widget/index.html`만 고쳐 push하면 전 PC가 다음 실행부터 반영.
//   exe를 다시 뿌리지 않아도 되게 만드는 게 이 구조의 요점이다(08 반출납의 "Pages 수정=즉시 라이브"와 같은 결).
//
// 빌드: 윈도우 내장 컴파일러만 쓴다(.NET SDK 설치 0). `설치.bat` 참고.
//   csc.exe /target:winexe /platform:x64 ... 근태위젯.cs
// 문법: **C# 5**(내장 csc 한계) — 문자열 보간·식 본문 멤버·nameof·?. 금지.
//
// 설계 근거 = docs/4_설계_2026-07-30_근태위젯_유저플로우_사전구현.md
//   · 알약은 **읽기 전용**(도장·연차는 앱 창이 PIN 게이트를 거쳐 한다)
//   · 모서리·테두리색·그림자는 **윈도우가 그린다**(DWM) — CSS로 또 그리면 경계 픽셀이 어긋난다(21차 교훈)
//   · 타이머로 상태를 재지 않는다 — 페이지가 서버 시각으로 매번 계산한다(PC가 꺼져 있으면 타이머는 안 돈다)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Net;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

static class Cfg {
    public const string PILL_URL = "https://think-fact0ry.github.io/attend/widget/";
    public const string APP_URL = "https://think-fact0ry.github.io/attend/";
    public const string APP_ADMIN_URL = "https://think-fact0ry.github.io/attend/?admin=1";
    public const string CARD_URL = "https://think-fact0ry.github.io/attend/call/";   // 전화 카드(17판)
    public const int APP_W = 460;   // Chrome 창 하한(~500px) 밖이라 폰 목업(480px 미디어쿼리)이 안 켜진다
    public const int WIDE_W = 1180;  // 상담일지 초안(attend case/) 두 칸 = 왼쪽 목록 340 + 종이 — 화면이 좁으면 들어가는 만큼(화면 오른쪽 끝 8px 안), 900 아래면 왼쪽으로 밂
    public const int WIDE_MIN = 900; // 안 창이 「넓은 창이 필요해요」로 떨어지는 폭(case/ WIDE_MIN과 같은 값)
    public const int APP_H = 860;
    public const int PILL_H = 34;
    public const int GAP = 8;
    // 알약 창의 제목 — 테두리가 없어 **화면엔 안 보이지만**, 두 번째 인스턴스가 우리를 찾아내는 이름이다.
    //   앱 창 제목('생각공작소 근태')과 겹치면 엉뚱한 창을 찾으므로 다르게 둔다. 시험판은 또 다르게(진짜 알약을 부르지 않게).
    public static string PILL_TITLE { get { return Test ? "생각공작소 근태 알약 시험판" : "생각공작소 근태 알약"; } }
    // ── 시험판(4판 10-10) — `근태위젯.exe --test` ──
    //   지금 떠 있는 알약을 **안 건드리고** 새 판을 눈·귀로 확인하려고 둔다: 저장소 폴더·뮤텍스·창 이름·부르는 신호가 전부 따로이고,
    //   업데이트 확인·바로가기 이름 바꾸기를 안 하며, 트레이에 「시험:」 메뉴가 붙는다. Main 첫 줄에서만 세운다.
    public static bool Test = false;
    // 사람이 보는 프로그램 이름(D12 「생각공작소」) — 오류 창·알림 풍선·트레이 글자. 앱 창 제목과 「근태」 메뉴는 행정 앱 이름 결정에 묶여 그대로.
    public static string Title { get { return Test ? "생각공작소 시험판" : "생각공작소"; } }
    // ── 판 번호·자동 업데이트(2026-10-09, 문의 알리미 1-c — 유성 「업데이트해도 재설치 안 하게」) ──
    //   ⚠️이 파일을 고치면 **SHELL_VER를 올리고** `node tools/위젯배포/publish.js`로 올린다(안 올리면 스크립트가 거부).
    //   각 PC가 6시간마다 attend/pc/ver.txt를 보고, 서명이 맞는 더 높은 판이면 받아서 **그 PC에서 만들고** 쉬는 틈에 바꿔 끼운다.
    public const int SHELL_VER = 20;   // 19 = 알약과 카드가 늘고 줄 때 프로그램이 모니터 갱신에 맞춰 움직임(Glide — 두 번에 나눠 튀고 0.3초씩 멈추던 것) 2027-01-02 / 18 = 알약과 카드의 윈도우 테두리를 끄고 화면이 가장자리까지 그림(edge) + 카드와 미리보기가 알약 아래(그림자가 알약 색을 안 물들임) 2027-01-02 / 17 = 전화가 오면 알약 위에 뜨는 카드 창(CardWin, caps card) + 알약 폭 한도 420 → 560 2027-01-02, 아직 안 올림 / 16 = 스케줄표 창이 행정 채팅만큼 오른쪽으로 늘어남(side) 2027-01-02, 아직 안 올림 / 15 = 알약의 스케줄표 칸이 스케줄표 창을 바로 엶(sched) 12-31 / 14 = 알림창 점 색(notify dot, 등급 = 초록) 12-30 / 13 = 스케줄표 창의 윈도우 제목 줄(─ □ ×)을 없앰, 화면이 못 뜨면 돌아옴 12-29 / 12 = 스케줄표는 크롬이 아니라 우리 창(SchedWin)으로 + 앱 창은 늘 최소폭으로 열림(자리와 높이만 기억 — 넓혀 둔 폭으로 다시 열리면 폰 목업으로 시작했다) 12-29 / 11 = 새 판이 기다리는데 알약이 펼쳐진 채 1분 손을 안 대면 접어 달라고 함(fold) 12-22 / 10 = 알약 비밀번호를 키보드로(keys — 눌러서 연 비밀번호 화면만 키보드를 받고, 접히면 쓰던 창으로 돌려줌) 12-22 / 9 = 최소화했다 되돌릴 때마다 앱 창이 38px씩 커지던 것 12-22 / 8 = 앱 창이 가려졌나를 알약에 알림(appwin front) + close-app — 보이면 「행정앱 닫기」, 가려졌거나 최소화면 「행정앱 열기」 = 앞으로 12-22 / 7 = 상담일지 초안 메뉴에서만 창 넓힘(wide/narrow — 왼쪽 끝 고정, 오른쪽으로, 넓힌 채 닫아도 좁은 폭으로 기억) 12-20 / 6 = 늦은 퇴근 물음이 알약 자리에서 커짐(state grow, caps grow) 11-04 / 5 = 자동 실행 바로가기 --startup(부팅 때 앱 창이 혼자 뜨던 것) 10-24 / 4 = 문의 알림(소리·두 번 흔들림·미리보기)·앱 열기(닫지 않음)·이름 「생각공작소」 10-10 / 3 = 알약 배율(125%·150% PC에서 잘림) 10-09
    public const string PC_URL = "https://think-fact0ry.github.io/attend/pc/";
    // 서명 확인용 **공개** 열쇠(RSA 3072). 비밀 열쇠는 레포 밖(유성 노트북 %USERPROFILE%\.saenggak\pc-sign.pem) —
    //   깃허브 계정만 털려서는 가짜 판을 못 만든다. 열쇠를 바꾸면 이 줄이 바뀌므로 전 PC 재설치 1회.
    public const string SIGN_PUB = "<RSAKeyValue><Modulus>xvr81ueM/4A9/i4xtaOXkI6T/iQJSp+VKhEF+4iO4M+KN6mRRdOEcdZfqMgLyxaELJvUkDNtK4bi4wLfWJmzTO6MJfWil721BU5gcAJOsB5zHkPprnzZwrk1X1eT4oFUwShUQ7xRkQvxytxNMbC2kfD6lr4d0VTacpH07zCRhNHG4VbeBLVUdI8VLKFJw45Y5Lp8nsLtxK/Cd2g9Evu+ffrd8Mb53JmS6lbYcOSeExbyoZ/7MML+tFZvXiJyG4l5obw48TM2bigPRSQO1eeF28a/Ejmwk/Jg20eIF0duDfihnBVH6VV/0EAAw0hj4kph4z12zShch3enc+2B+h5vJalLJmEDmVpsR2ceToib/f+iufC7sGl/UcgVLlQBPx7k039HV+UijO8j2eS2dyGRpob9CFHxnbw7fOzfiPH5sQyK4kTckbqt2exEr8klhbhIYwtayNxVD1u0Yovq3vO5t+Af5zy5/IhCg/KZJaVESq3E03r0yH4SsdBWlSvtJvuV</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";
    public static string ExeDir() { return Path.GetDirectoryName(Application.ExecutablePath); }
    public static string DataDir() {
        string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "생각공작소\\근태위젯" + (Test ? "_시험" : ""));
        Directory.CreateDirectory(p);
        return p;
    }
    // 문서 로드 URL에 캐시버스터(08-01 실사고): Pages HTTP 캐시(max-age 10분)가 push 직후의 옛 HTML을
    //   돌려줘 위젯을 재시작해도 옛 코드가 떴다(sw network-first의 fetch도 HTTP 캐시를 탄다).
    //   URL이 매번 유니크하면 캐시 미스가 확정이라 상주 문서가 항상 신선하다.
    public static string Bust(string url) {
        int h = url.IndexOf('#');   // # 뒤에 붙이면 그 값이 깨진다(스케줄표의 한 번 쓰는 번호, 12판)
        string tail = h >= 0 ? url.Substring(h) : "", u = h >= 0 ? url.Substring(0, h) : url;
        return u + (u.IndexOf('?') >= 0 ? "&" : "?") + "b=" + DateTime.Now.Ticks + tail;
    }
}

static class Native {
    public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWA_BORDER_COLOR = 34, DWMWCP_ROUND = 2, DWM_NONE = unchecked((int)0xFFFFFFFE);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int s);

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)]
    public struct APPBARDATA { public int cbSize; public IntPtr hWnd; public int uCallbackMessage; public int uEdge; public RECT rc; public int lParam; }
    public const int ABM_GETTASKBARPOS = 5, ABE_TOP = 1, ABE_BOTTOM = 3;
    [DllImport("shell32.dll")] public static extern IntPtr SHAppBarMessage(int m, ref APPBARDATA d);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string w);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string w);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);

    // 전체화면 게임·발표·집중모드에서는 알약을 감춘다(문서화된 API)
    public const int QUNS_BUSY = 2, QUNS_RUNNING_D3D_FULL_SCREEN = 3, QUNS_PRESENTATION_MODE = 4;
    [DllImport("shell32.dll")] public static extern int SHQueryUserNotificationState(out int state);

    // 테두리 없는 창을 사용자가 끌어 옮기게 하는 표준 수법 — 마우스 캡처를 놓고
    //   "제목 표시줄을 눌렀다"고 윈도우에 알린다. 그 뒤 이동은 윈도우가 알아서 한다.
    public const int WM_NCLBUTTONDOWN = 0xA1, HTCAPTION = 2, WM_ENTERSIZEMOVE = 0x0231, WM_EXITSIZEMOVE = 0x0232;
    [DllImport("user32.dll")] public static extern bool ReleaseCapture();
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int msg, int wp, int lp);

    // 항상-위를 **실제 Z순서로** 다시 올린다. WinForms의 `TopMost` 속성은 우리가 저장한 bool이라
    //   창이 실제로 다른 창 밑으로 밀려나도 계속 true를 돌려준다 → `if(!TopMost) TopMost=true`는 영영 안 돈다.
    //   (2026-07-31 유성 "알약이 갑자기 없어졌는데" — 창은 보이는 상태로 제자리에 있었고 최상위 플래그도 켜져 있었지만,
    //    그 좌표의 맨 위 창을 물으면 VS Code가 나왔다. 플래그만 남고 순서를 잃은 상태.)
    public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    public const int SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010;
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, int flags);

    // 앱 창 가장자리 인셋(③ 08-01) — 시스템 프레임 두께를 그대로 쓴다(96dpi=8px, 그중 7px는 화면에 안 보이는 영역)
    public const int SM_CXFRAME = 32, SM_CYFRAME = 33, SM_CXPADDEDBORDER = 92;
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int i, uint dpi);
    public static int MetricOf(IntPtr h, int i) { try { return GetSystemMetricsForDpi(i, (uint)GetDpiForWindow(h)); } catch (EntryPointNotFoundException) { return GetSystemMetrics(i); } }   // 그 창이 있는 모니터의 배율로(모니터마다 배율이 다를 때)
    public static bool TaskbarHides() { var d = new APPBARDATA(); d.cbSize = Marshal.SizeOf(typeof(APPBARDATA)); return (SHAppBarMessage(4, ref d).ToInt64() & 1) != 0; }   // 4 = ABM_GETSTATE, 1 = 작업 표시줄 자동 숨김
    // 마지막 입력(키보드·마우스) 시각 — 업데이트를 사람이 안 쓰는 틈에만 적용하려고(1-c)
    [StructLayout(LayoutKind.Sequential)] public struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
    [DllImport("user32.dll")] public static extern bool GetLastInputInfo(ref LASTINPUTINFO p);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);   // 창이 놓인 모니터의 배율(96=100%)
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();     // 지금 사람이 쓰는 창 — 앱 창이면 「보고 있음」(4판 알림 판정)

    // 프로세스끼리 한 마디 주고받기(2026-08-05) — 작업표시줄에 고정한 아이콘을 눌렀을 때
    //   **이미 떠 있는 알약**에게 "네가 나와라"를 전한다. 파이프·소켓을 들일 일이 아니다.
    //   `RegisterWindowMessage`는 이름이 같으면 시스템 전체에서 같은 번호를 준다 = 약속된 채널.
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr wp, IntPtr lp);
    public static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);

    // 이 창만 막는 물음(12판). WinForms MessageBox는 같은 프로그램의 창을 전부 막아, 물음이 떠 있는 동안 알약으로 퇴근도 못 한다
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int MessageBoxW(IntPtr h, string text, string title, int type);
    // 창마다 다른 작업 표시줄 이름(12판). 안 나누면 고정해 둔 「생각공작소」 아이콘이 행정앱을 열지 않고 떠 있는 스케줄표를 올린다
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore { void GetCount(out uint n); void GetAt(uint i, out PropKey k); void GetValue(ref PropKey k, out PropVar v); void SetValue(ref PropKey k, ref PropVar v); void Commit(); }
    [StructLayout(LayoutKind.Sequential)] struct PropKey { public Guid g; public uint id; }
    [StructLayout(LayoutKind.Sequential)] struct PropVar { public ushort type, a, b, c; public IntPtr p, q; }
    [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr h, ref Guid g, out IPropertyStore s);
    public static void TaskbarId(IntPtr h, string id) {
        IPropertyStore st = null; PropVar v = new PropVar();
        try {
            Guid g = typeof(IPropertyStore).GUID;
            if (SHGetPropertyStoreForWindow(h, ref g, out st) != 0) return;
            PropKey k = new PropKey(); k.g = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"); k.id = 5;   // PKEY_AppUserModel_ID
            v.type = 31; v.p = Marshal.StringToCoTaskMemUni(id);   // VT_LPWSTR
            st.SetValue(ref k, ref v);
        } catch (Exception) { }   // 못 나눠도 창은 쓸 수 있다
        finally { if (v.p != IntPtr.Zero) Marshal.FreeCoTaskMem(v.p); if (st != null) Marshal.ReleaseComObject(st); }
    }

    // 창 겹침 보기(8판 Cover)
    public const int GW_HWNDPREV = 3, GWL_EXSTYLE = -20, DWMWA_EXTENDED_FRAME_BOUNDS = 9, DWMWA_CLOAKED = 14;
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int s);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int s);
}

// ── 앱 창이 다른 창에 가려졌나(8판, 2026-12-22 유성) ───────────────
//   「맨 앞 창(GetForegroundWindow)인가」로 보면 안 된다 — 알약을 누르는 순간 알약이 맨 앞 창이 된다. 그래서 **겹침 순서**를 본다:
//   앱 창보다 위에 있는 창 가운데, 앱 자리와 눈에 띄게 겹치는 보통 창이 있으면 가려진 것.
//   안 세는 것 = 우리 창(알약, 미리보기), 숨은 창과 다른 바탕화면의 창(cloaked), 늘 위에 뜨는 창과 도구, 투명, 초점 안 받는 덧그림 창
//     (앱을 앞으로 올려도 그 위로는 못 가고, 눈에 안 보이는 것이 많아 세면 「닫기」가 영영 안 나온다).
static class Cover {
    public const int MIN_OVERLAP = 40;   // 이보다 얇게 걸친 것은 가려진 것으로 안 친다(px)
    const int SKIP = 0x8 | 0x20 | 0x80 | 0x08000000;   // TOPMOST, TRANSPARENT, TOOLWINDOW, NOACTIVATE
    static bool Rect(IntPtr h, out Native.RECT r) {   // 눈에 보이는 테두리(GetWindowRect는 안 보이는 7px를 더한다)
        if (Native.DwmGetWindowAttribute(h, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out r, 16) == 0 && r.right > r.left) return true;
        return Native.GetWindowRect(h, out r);
    }
    // count = 우리 창이지만 보통 창처럼 세는 것(12판 스케줄표 창 — 넓어서 앱을 덮는다. 안 세면 알약이 「닫기」로 남아, 앱을 부르려다 닫는다)
    public static bool Covered(IntPtr app, uint ownPid, IntPtr count = default(IntPtr)) {
        Native.RECT a, r;
        if (Native.IsIconic(app)) return true;   // 최소화 = 안 보임
        int mine;
        if (Native.DwmGetWindowAttribute(app, Native.DWMWA_CLOAKED, out mine, 4) == 0 && mine != 0) return true;   // 다른 바탕화면에 있음 = 안 보임
        if (!Rect(app, out a)) return false;
        IntPtr h = app;
        for (int i = 0; i < 2000; i++) {   // 도는 동안 순서가 바뀌어 맴도는 것 막기
            h = Native.GetWindow(h, Native.GW_HWNDPREV);
            if (h == IntPtr.Zero) return false;
            if (!Native.IsWindowVisible(h) || Native.IsIconic(h)) continue;
            if ((Native.GetWindowLong(h, Native.GWL_EXSTYLE) & SKIP) != 0) continue;
            uint pid; Native.GetWindowThreadProcessId(h, out pid);
            if (pid == ownPid && h != count) continue;
            int cloak;
            if (Native.DwmGetWindowAttribute(h, Native.DWMWA_CLOAKED, out cloak, 4) == 0 && cloak != 0) continue;
            if (!Rect(h, out r)) continue;
            if (Math.Min(a.right, r.right) - Math.Max(a.left, r.left) >= MIN_OVERLAP
                && Math.Min(a.bottom, r.bottom) - Math.Max(a.top, r.top) >= MIN_OVERLAP) return true;
        }
        return false;
    }
}

// ── 약속된 창 메시지 ────────────────────────────────────────────
//   `TaskbarCreated`는 **윈도우가 정한 이름**이다 — 탐색기가 작업표시줄을 (다시) 만들 때 모든 최상위 창에
//   뿌린다. 부팅 중 셸이 아직 트레이를 못 만든 시점에 우리가 아이콘을 넣었다면 그 등록은 실패했을 수 있고,
//   이 신호가 "지금 다시 넣어라"는 유일한 공식 통보다.
static class Msg {
    // ⚠️Show는 **처음 쓸 때** 만든다(4판). `static readonly` 초기화는 런타임이 Main보다 먼저 돌릴 수 있어서
    //   `--test`를 읽기 전에 진짜 알약과 같은 이름으로 굳을 수 있다 → 시험판이 진짜 알약을 부르게 된다.
    static int show = 0;
    public static int Show { get { if (show == 0) show = Native.RegisterWindowMessage("생각공작소_근태위젯_SHOW" + (Cfg.Test ? "_시험" : "")); return show; } }
    public static readonly int TaskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
}

// ── 언제 떴나 ───────────────────────────────────────────────────
//   2026-08-05 현아쌤 "근태관리 어디서 찍나요? 숨겨진 아이콘에는 안 보이고" → 5분 뒤 "방금 생겼어요".
//   트레이 아이콘은 프로세스가 뜨는 즉시 만들어지므로(BuildTray는 Application.Run 전) 그 5분은
//   **프로세스가 아직 없던 시간**이다. 그런데 우리는 시작 시각을 한 번도 안 남겨서 사후 확인이 불가능했다.
//   → 부팅 후 몇 초에 떴는지를 로그와 서버에 남긴다. 사람 기억에 묻지 않기 위한 계측이다.
static class Boot {
    public static readonly DateTime At = DateTime.Now;
    public static readonly int UpSec = UpSeconds();
    public static bool Sent = false;   // 페이지에 한 번만 넘긴다(다시 읽기로 ready가 또 와도 재전송 안 함)
    static int UpSeconds() {
        // `Environment.TickCount`는 int라 24.9일에 음수로 넘어간다 — 그때도 양수 초가 나오게 편다.
        long t = Environment.TickCount;
        if (t < 0) t += 4294967296L;
        return (int)(t / 1000);
    }
}

// ── 알약 위치 기억 ──────────────────────────────────────────────
//   유성이 직접 옮긴 자리가 있으면 그걸 쓰고, 없으면 트레이 왼쪽에 자동 배치한다.
//   비밀이 아니므로 평문(암호화 불요). 화면 밖이면 무시하고 자동 배치로 되돌린다.
static class Pos {
    static string File_() { return Path.Combine(Cfg.DataDir(), "pos.txt"); }
    public static bool Has = false;
    public static int X = 0, Y = 0;
    public static void Load() {
        try {
            if (!File.Exists(File_())) return;
            string[] p = File.ReadAllText(File_()).Split(',');
            if (p.Length == 2 && int.TryParse(p[0], out X) && int.TryParse(p[1], out Y)) Has = true;
        } catch (Exception) { Has = false; }
    }
    public static void Save(int x, int y) {
        X = x; Y = y; Has = true;
        try { File.WriteAllText(File_(), x + "," + y); } catch (Exception) { }
    }
    public static void Clear() {
        Has = false;
        try { if (File.Exists(File_())) File.Delete(File_()); } catch (Exception) { }
    }
}

// ── 앱 창 위치·크기 기억 ────────────────────────────────────────
//   유성 07-31 "앱 창이 이전 크기·위치를 기억하게" — 알약 Pos와 같은 결(평문·화면 밖이면 버림).
//   저장은 사용자가 창을 옮기거나 늘렸을 때(ResizeEnd)와 닫을 때. 흔적은 이 파일 하나 = 폴더 삭제로 소멸.
static class AppPos {
    static string File_() { return Path.Combine(Cfg.DataDir(), "appwin.txt"); }
    public static bool Has = false;
    public static int X, Y, W, H;
    public static void Load() {
        try {
            if (!File.Exists(File_())) return;
            string[] p = File.ReadAllText(File_()).Split(',');
            if (p.Length == 4 && int.TryParse(p[0], out X) && int.TryParse(p[1], out Y)
                && int.TryParse(p[2], out W) && int.TryParse(p[3], out H)
                && W >= 200 && H >= 300) Has = true;   // 깨진 값이면 기억 없음으로(자동 배치 폴백)
        } catch (Exception) { Has = false; }
    }
    public static void Save(int x, int y, int w, int h) {
        X = x; Y = y; W = w; H = h; Has = true;
        try { File.WriteAllText(File_(), x + "," + y + "," + w + "," + h); } catch (Exception) { }
    }
}

// ── 스케줄표 창 자리·크기(12판) ─────────────────────────────────
//   앱 창(AppPos)과 따로 기억한다 — 앱 창은 늘 최소폭이고 이 창은 넓게 쓴다. 최대화해 두었으면 다음에도 최대화로.
static class SchedPos {
    static string File_() { return Path.Combine(Cfg.DataDir(), "schedwin.txt"); }
    public static bool Load(out Rectangle r, out bool max) {
        r = Rectangle.Empty; max = false;
        try {
            string[] p = File.ReadAllText(File_()).Split(',');
            int x, y, w, h;
            if (p.Length != 5 || !int.TryParse(p[0], out x) || !int.TryParse(p[1], out y) || !int.TryParse(p[2], out w) || !int.TryParse(p[3], out h) || w < 200 || h < 200) return false;
            r = new Rectangle(x, y, w, h); max = p[4].Trim() == "1";
            return true;
        } catch (Exception) { return false; }   // 파일이 없거나 깨졌으면 처음처럼
    }
    public static void Save(Rectangle r, bool max) {
        try { File.WriteAllText(File_(), r.X + "," + r.Y + "," + r.Width + "," + r.Height + "," + (max ? "1" : "0")); } catch (Exception) { }
    }
}

// ── 바깥 링크 → 기본 브라우저 ───────────────────────────────────
//   ⚠️http/https만 연다. 구판은 받은 주소를 그대로 실행해 file:·임의 프로토콜로 **PC 프로그램을 띄울 수 있었다**
//   (= 깃허브 계정이 사무실 PC 열쇠 — 2026-10-09 엄격 검토). 업데이트 서명은 이 구멍이 막혀야 의미가 있다.
static class Outside {
    public static void Open(string uri) {
        Uri u;
        if (Uri.TryCreate(uri, UriKind.Absolute, out u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)) {
            try { Process.Start(u.AbsoluteUri); } catch (Exception) { }
        } else AppWin.EdgeLog("외부 열기 거절(웹 주소 아님): " + (u != null ? u.Scheme : "형식 오류"));
    }
}

// ── 세션 보관 ───────────────────────────────────────────────────
//   위젯 토큰은 **앱의 localStorage와 따로** 호스트가 들고 있다. 그래야 "앱은 잠겨 PIN을 묻는데
//   알약은 계속 보인다"(유성 확정)가 성립한다. 자정이 지나면 버린다(하루 단위 리셋).
static class Session {
    static string File_() { return Path.Combine(Cfg.DataDir(), "state.dat"); }
    public static string Token = "", Emp = "", Day = "";

    public static void Load() {
        try {
            if (!File.Exists(File_())) return;
            byte[] enc = File.ReadAllBytes(File_());
            byte[] raw = ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser);
            string[] p = Encoding.UTF8.GetString(raw).Split('\n');
            if (p.Length >= 3) { Token = p[0]; Emp = p[1]; Day = p[2]; }
            if (Day != DateTime.Now.ToString("yyyy-MM-dd")) Clear();   // 자정 리셋
        } catch (Exception) { Clear(); }
    }
    public static void Save(string token, string emp) {
        if (token == null || token == "") { Clear(); return; }   // 빈 토큰을 저장하면 "로그인한 척"이 남는다
        Token = token; Emp = emp; Day = DateTime.Now.ToString("yyyy-MM-dd");
        try {
            byte[] raw = Encoding.UTF8.GetBytes(Token + "\n" + Emp + "\n" + Day);
            File.WriteAllBytes(File_(), ProtectedData.Protect(raw, null, DataProtectionScope.CurrentUser));
        } catch (Exception) { }
    }
    public static void Clear() {
        Token = ""; Emp = ""; Day = "";
        try { if (File.Exists(File_())) File.Delete(File_()); } catch (Exception) { }
    }
    public static bool RolledOver() { return Day != "" && Day != DateTime.Now.ToString("yyyy-MM-dd"); }
}

// ── 아주 작은 JSON 읽기 (필요한 필드만) ──────────────────────────
//   직렬화기를 들이지 않는다 — 주고받는 건 필드 5개뿐이고, 의존을 늘리면 배포가 무거워진다.
static class J {
    public static string Str(string json, string key) {
        string k = "\"" + key + "\"";
        int i = json.IndexOf(k);
        if (i < 0) return null;
        i = json.IndexOf(':', i + k.Length);
        if (i < 0) return null;
        i++;
        while (i < json.Length && (json[i] == ' ' || json[i] == '\t')) i++;
        if (i >= json.Length) return null;
        if (json[i] != '"') {              // 숫자·true·false
            int e = i;
            while (e < json.Length && json[e] != ',' && json[e] != '}') e++;
            return json.Substring(i, e - i).Trim();
        }
        i++;
        var sb = new StringBuilder();
        while (i < json.Length && json[i] != '"') {
            if (json[i] == '\\' && i + 1 < json.Length) { i++; sb.Append(json[i] == 'n' ? '\n' : json[i]); }
            else sb.Append(json[i]);
            i++;
        }
        return sb.ToString();
    }
    public static bool Bool(string json, string key) { return Str(json, key) == "true"; }
    // 로그 꼬리표 — 값이 있으면 " (값)"을, 없으면 빈 문자열을. ⚠️토큰·PIN을 담는 키에는 쓰지 말 것(0-10).
    public static string Tail(string json, string key) {
        string v = Str(json, key);
        return (v == null || v == "") ? "" : (" (" + v + ")");
    }
    public static int Int(string json, string key, int dflt) {
        int v; string s = Str(json, key);
        return (s != null && int.TryParse(s, out v)) ? v : dflt;
    }
    public static string Esc(string s) { return (s == null ? "" : s.Replace("\\", "\\\\").Replace("\"", "\\\"")); }
    // 따옴표까지 붙인 JSON 문자열 — Esc와 달리 줄바꿈·제어 문자도 이스케이프한다(4판 미리보기: 학부모 글에 줄바꿈이 섞여 와도 JSON이 안 깨지게)
    public static string Q(string s) {
        var sb = new StringBuilder("\"");
        foreach (char c in (s ?? "")) {
            if (c == '"') sb.Append("\\\"");
            else if (c == '\\') sb.Append("\\\\");
            else if (c == '\n') sb.Append("\\n");
            else if (c == '\r') sb.Append("\\r");
            else if (c == '\t') sb.Append("\\t");
            else if (c < 0x20 || c == (char)0x2028 || c == (char)0x2029) sb.Append("\\u" + ((int)c).ToString("x4"));
            else sb.Append(c);
        }
        return sb.Append('"').ToString();
    }
}

// ── 자동 업데이트 (2026-10-09, 1-c) ─────────────────────────────
//   흐름: 확인(6시간마다) → ver.txt 서명 확인 → 파일 받고 해시 확인 → **이 PC에서 만든다**(받은 exe는 SmartScreen에 막힌다 —
//   설치와 같은 이유) → 만든 exe를 `--selftest`로 한 번 돌려 본다 → 쉬는 틈(패널 접힘·앱 창 닫힘·손 1분 안 닿음)에
//   파일을 바꿔 끼우고 새 판으로 다시 켠다 → 새 판이 알약을 띄우면(ready) 확정, 3분 안에 못 띄우거나 죽으면 옛 판으로 되돌린다.
//   ⚠️판 파일 이름은 영문(zip 압축이 한글 이름을 깨뜨릴 수 있다) — 설치 폴더 이름과의 대응은 DestOf 한 곳.
//   설계·위험 = docs/4_설계_2026-10-08_문의알리미_1단계.md §3(10-09 엄격 검토).
static class Upd {
    static void Log(string m) { AppWin.EdgeLog("업데이트: " + m); }
    public static volatile string Ready = null;   // 만들고 시험까지 끝난 새 판 폴더 — 쉬는 틈에 적용
    public static int ReadyVer = 0;
    static int busy = 0, failedVer = 0;           // failedVer = 이 판은 실패 → 더 높은 판이 올라올 때까지 다시 안 만든다
    static string Marker() { return Path.Combine(Cfg.DataDir(), "updated.txt"); }

    // 판 파일 이름 → 설치 폴더 이름. null = 만들 때만 쓰고 설치 폴더엔 안 둔다(widget.cs·app.manifest)
    public static string DestOf(string n) {
        if (n == "on.ico") return "근태위젯.ico";
        if (n == "off.ico") return "근태위젯_off.ico";
        if (n.StartsWith("lib/") && n.EndsWith(".dll")) return n.Substring(4);
        return null;
    }

    public static void CheckAsync() {
        if (Ready != null || Interlocked.Exchange(ref busy, 1) == 1) return;
        ThreadPool.QueueUserWorkItem(delegate {
            try { Check(); } catch (Exception ex) { Log("확인 실패 " + ex.Message); }
            finally { Interlocked.Exchange(ref busy, 0); }
        });
    }
    static byte[] Get(string rel) {
        using (var w = new WebClient()) {
            w.Headers[HttpRequestHeader.CacheControl] = "no-cache";
            return w.DownloadData(new Uri(Cfg.PC_URL + rel + "?b=" + DateTime.Now.Ticks));   // Pages 10분 캐시 회피(Cfg.Bust와 같은 이유)
        }
    }
    static void Check() {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        string txt = Encoding.UTF8.GetString(Get("ver.txt")).Replace("\r\n", "\n");
        int si = txt.IndexOf("\nsig=");
        if (si < 0) { Log("ver.txt에 서명 줄이 없음"); return; }
        string body = txt.Substring(0, si + 1);   // 서명 대상 = sig 줄 앞 전부(마지막 줄바꿈 포함) — publish.js와 같은 규칙
        string sig = txt.Substring(si + 5).Trim();
        int ver = 0; var files = new List<string[]>();
        foreach (string line in body.Split('\n')) {
            if (line.StartsWith("ver=")) int.TryParse(line.Substring(4), out ver);
            else if (line.StartsWith("f=")) { string[] p = line.Substring(2).Split('|'); if (p.Length == 2) files.Add(p); }
        }
        if (ver <= Cfg.SHELL_VER || ver == failedVer) return;   // 새 판 없음 = 조용히
        if (!Verify(Encoding.UTF8.GetBytes(body), sig)) { Log("서명이 안 맞음 — 판 " + ver + " 거절"); failedVer = ver; return; }
        Log("새 판 " + ver + " (지금 " + Cfg.SHELL_VER + ") — 받는 중");
        string stage = Path.Combine(Path.Combine(Cfg.DataDir(), "upd"), ver.ToString());
        if (Directory.Exists(stage)) Directory.Delete(stage, true);
        Directory.CreateDirectory(Path.Combine(stage, "lib"));
        bool hasCs = false;
        foreach (string[] f in files) {
            string n = f[0];
            if (n.IndexOf("..") >= 0 || n.IndexOf('\\') >= 0 || n.IndexOf(':') >= 0 || n.StartsWith("/")) { Log("이상한 파일 이름 거절 " + n); failedVer = ver; return; }
            byte[] b = Get(n);
            if (Hex(SHA256.Create().ComputeHash(b)) != f[1].Trim().ToLowerInvariant()) { Log("해시가 안 맞음 " + n); failedVer = ver; return; }
            File.WriteAllBytes(Path.Combine(stage, n.Replace('/', '\\')), b);
            if (n.StartsWith("lib/")) File.WriteAllBytes(Path.Combine(stage, n.Substring(4)), b);   // 시험 실행용 — exe 옆에 있어야 로드된다
            if (n == "widget.cs") hasCs = true;
        }
        if (!hasCs) { Log("소스가 없음"); failedVer = ver; return; }
        string exe = Path.Combine(stage, "근태위젯.exe"), err;
        if (!Compile(stage, exe, out err)) { Log("만들기 실패 " + err); failedVer = ver; return; }
        if (!SelfTest(exe)) { Log("시험 실행 실패"); failedVer = ver; return; }
        Log("판 " + ver + " 준비 끝 — 쉬는 틈에 바꿔 끼움");
        ReadyVer = ver; Ready = stage;
    }
    static bool Verify(byte[] data, string sigB64) {
        try {
            using (var rsa = new RSACryptoServiceProvider(new CspParameters(24))) {   // 24 = PROV_RSA_AES(SHA256 지원)
                rsa.PersistKeyInCsp = false;
                rsa.FromXmlString(Cfg.SIGN_PUB);
                return rsa.VerifyData(data, CryptoConfig.MapNameToOID("SHA256"), Convert.FromBase64String(sigB64));
            }
        } catch (Exception) { return false; }
    }
    static string Hex(byte[] h) { var sb = new StringBuilder(); foreach (byte x in h) sb.Append(x.ToString("x2")); return sb.ToString(); }

    // install.ps1과 같은 명령(참조·아이콘·매니페스트). ⚠️종료 코드와 파일 둘 다 본다 —
    //   csc는 실패해도 옛 파일을 지우지 않는다(10-09 실측: install.ps1이 이걸로 「다 됐습니다」를 오판했다).
    public static bool Compile(string src, string outExe, out string err) {
        string fw = @"C:\Windows\Microsoft.NET\Framework64\v4.0.30319";
        var a = new StringBuilder("/nologo /codepage:65001 /target:winexe /platform:x64");
        a.Append(" \"/win32manifest:" + Path.Combine(src, "app.manifest") + "\"");
        a.Append(" \"/win32icon:" + Path.Combine(src, "off.ico") + "\"");
        a.Append(" \"/out:" + outExe + "\"");
        foreach (string r in new string[] { "System.dll", "System.Drawing.dll", "System.Windows.Forms.dll", "System.Core.dll", "System.Security.dll", "netstandard.dll" })
            a.Append(" \"/r:" + Path.Combine(fw, r) + "\"");
        a.Append(" \"/r:" + Path.Combine(src, @"lib\Microsoft.Web.WebView2.Core.dll") + "\"");
        a.Append(" \"/r:" + Path.Combine(src, @"lib\Microsoft.Web.WebView2.WinForms.dll") + "\"");
        a.Append(" \"" + Path.Combine(src, "widget.cs") + "\"");
        try { if (File.Exists(outExe)) File.Delete(outExe); } catch (Exception) { }
        var psi = new ProcessStartInfo(Path.Combine(fw, "csc.exe"), a.ToString());
        psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.RedirectStandardOutput = true;
        psi.StandardOutputEncoding = Encoding.UTF8;
        using (var p = Process.Start(psi)) {
            string o = p.StandardOutput.ReadToEnd();
            p.WaitForExit(120000);
            err = o.Length > 300 ? o.Substring(0, 300) : o;
            return p.HasExited && p.ExitCode == 0 && File.Exists(outExe);
        }
    }
    static bool SelfTest(string exe) {
        var psi = new ProcessStartInfo(exe, "--selftest");
        psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.WorkingDirectory = Path.GetDirectoryName(exe);
        using (var p = Process.Start(psi)) {
            if (!p.WaitForExit(20000)) { try { p.Kill(); } catch (Exception) { } return false; }
            return p.ExitCode == 0;
        }
    }
    // 새 exe가 `--selftest`로 불렸을 때: 뜨지 않고, WebView2 부품이 로드되는지만 보고 끝낸다(뮤텍스·창·트레이 0)
    public static int SelfTestMain() {
        try {
            string v = CoreWebView2Environment.GetAvailableBrowserVersionString();
            return string.IsNullOrEmpty(v) ? 3 : 0;
        } catch (Exception) { return 2; }
    }

    // 바꿔 끼우기(UI 스레드, 쉬는 틈에). 돌고 있는 exe·dll도 **이름 바꾸기는 된다**(지우기·덮어쓰기는 안 됨) —
    //   그래서 옛 것을 .old로 옮기고 새 것을 그 자리에 둔다. 하나라도 실패하면 그 자리에서 전부 되돌린다.
    public static bool Apply() {
        string stage = Ready, dest = Cfg.ExeDir();
        if (stage == null) return false;
        var pairs = new List<string[]>();
        pairs.Add(new string[] { Path.Combine(stage, "근태위젯.exe"), Path.Combine(dest, "근태위젯.exe") });
        pairs.Add(new string[] { Path.Combine(stage, "on.ico"), Path.Combine(dest, DestOf("on.ico")) });
        pairs.Add(new string[] { Path.Combine(stage, "off.ico"), Path.Combine(dest, DestOf("off.ico")) });
        foreach (string d in Directory.GetFiles(Path.Combine(stage, "lib"), "*.dll"))
            pairs.Add(new string[] { d, Path.Combine(dest, DestOf("lib/" + Path.GetFileName(d))) });
        var done = new List<string>();
        try {
            foreach (string[] p in pairs) {
                if (!File.Exists(p[0])) continue;
                if (File.Exists(p[1]) && SameFile(p[0], p[1])) continue;
                string old = p[1] + ".old";
                if (File.Exists(old)) File.Delete(old);
                if (File.Exists(p[1])) File.Move(p[1], old);
                done.Add(p[1]);
                File.Copy(p[0], p[1]);
            }
        } catch (Exception ex) {
            Log("바꿔 끼우기 실패 — 되돌림: " + ex.Message);
            Undo(done); Ready = null; failedVer = ReadyVer; return false;
        }
        File.WriteAllText(Marker(), ReadyVer + "\n" + string.Join("\n", done.ToArray()));
        Log("판 " + ReadyVer + "으로 바꿔 끼움(" + done.Count + "개) — 다시 켬");
        Program.Relaunch();
        return true;
    }
    static bool SameFile(string a, string b) {
        try {
            var fa = new FileInfo(a); var fb = new FileInfo(b);
            if (fa.Length != fb.Length) return false;
            return Hex(SHA256.Create().ComputeHash(File.ReadAllBytes(a))) == Hex(SHA256.Create().ComputeHash(File.ReadAllBytes(b)));
        } catch (Exception) { return false; }
    }
    static void Undo(List<string> done) {
        foreach (string f in done) {
            try {
                if (File.Exists(f)) { string bad = f + ".bad"; if (File.Exists(bad)) File.Delete(bad); File.Move(f, bad); }
                if (File.Exists(f + ".old")) File.Move(f + ".old", f);
            } catch (Exception ex) { Log("되돌리기 실패 " + f + " " + ex.Message); }
        }
    }
    // 새 판으로 막 바뀐 상태인가(아직 알약이 한 번도 안 떴다)
    public static bool Unconfirmed() { return File.Exists(Marker()); }
    // 새 판이 알약을 띄웠다 = 확정. 옛 파일 정리
    public static void Confirm() {
        try {
            if (!File.Exists(Marker())) return;
            string[] l = File.ReadAllText(Marker()).Split('\n');
            for (int i = 1; i < l.Length; i++) { try { if (l[i] != "" && File.Exists(l[i] + ".old")) File.Delete(l[i] + ".old"); } catch (Exception) { } }
            File.Delete(Marker());
            Log("판 " + Cfg.SHELL_VER + " 정상 확인 — 옛 파일 정리");
            try { Directory.Delete(Path.Combine(Cfg.DataDir(), "upd"), true); } catch (Exception) { }
        } catch (Exception) { }
    }
    // 새 판이 죽었거나 3분 안에 알약을 못 띄웠다 → 옛 판으로 되돌리고 그걸로 다시 켠다
    public static void Rollback(string why) {
        try {
            string[] l = File.ReadAllText(Marker()).Split('\n');
            Log("판 " + l[0] + " 되돌림 — " + why);
            var done = new List<string>();
            for (int i = 1; i < l.Length; i++) if (l[i] != "") done.Add(l[i]);
            Undo(done);
            File.Delete(Marker());
            File.WriteAllText(Path.Combine(Cfg.DataDir(), "upd-bad.txt"), l[0]);   // 이 판은 다시 시도하지 않는다(옛 판이 읽음)
        } catch (Exception ex) { Log("되돌리기 오류 " + ex.Message); }
        Program.Relaunch();
    }
    // 옛 판이 되돌림 뒤 켜졌을 때 — 실패한 판 번호를 기억해 6시간마다 같은 판을 다시 깔지 않는다
    public static void LoadBad() {
        try { string f = Path.Combine(Cfg.DataDir(), "upd-bad.txt"); if (File.Exists(f)) int.TryParse(File.ReadAllText(f).Trim(), out failedVer); } catch (Exception) { }
    }
}

// ── 프로그램 이름 「생각공작소」(D12, 4판 10-10) ─────────────────
//   옛 설치는 시작 메뉴·자동 실행 바로가기를 「생각공작소 근태」로 만들었다. 재설치 없이 바꾸려고 켤 때마다 한 번 본다(멱등 — 옛 것이 없으면 아무것도 안 함).
//   ⚠️작업 표시줄 고정 아이콘은 안 건드린다 — 그건 바로가기의 **사본**(User Pinned)이라 이름을 바꿔도 화면이 안 따라오고
//     손대면 고정이 풀릴 수 있다(08-06 「고정 아이콘은 상태를 못 따라간다」와 같은 자리).
static class Names {
    public const string OLD_LNK = "생각공작소 근태.lnk", NEW_LNK = "생각공작소.lnk";
    public static void Fix() {
        foreach (Environment.SpecialFolder f in new Environment.SpecialFolder[] { Environment.SpecialFolder.Startup, Environment.SpecialFolder.Programs }) {
            try {
                string dir = Environment.GetFolderPath(f), o = Path.Combine(dir, OLD_LNK), n = Path.Combine(dir, NEW_LNK);
                if (!File.Exists(o)) continue;
                if (File.Exists(n)) File.Delete(o); else File.Move(o, n);
                AppWin.EdgeLog("바로가기 이름 → 생각공작소 (" + f + ")");
            } catch (Exception ex) { AppWin.EdgeLog("바로가기 이름 바꾸기 실패 " + ex.Message); }
        }
    }
}

// ── 자동 실행 바로가기 = `--startup`(5판 10-24, 유성 「재부팅 때 큰 창으로 비밀번호 … 위젯만 떠 있었으면」) ──
//   부팅 때 지킴이(5분 작업)와 시작프로그램 바로가기가 경주한다. 지킴이가 이기면 늦게 도는 바로가기가 두 번째 실행이 되어
//   고정 아이콘 클릭처럼 앱 창을 열었다. 바로가기에 `--startup`을 달면 Main이 조용히 물러난다.
//   이미 깔린 PC는 재설치 없이 이 판이 켜질 때 고친다(Names.Fix와 같은 자리, 멱등).
//   ⚠️시작 메뉴 바로가기는 안 건드린다 — 사람이 누르는 길이고, 작업 표시줄 고정도 그 사본이라 눌렀을 때 앱이 열려야 한다(26차-5).
static class AutoRun {
    public const string ARG = "--startup";
    public static void Fix() {
        try {
            string lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), Names.NEW_LNK);
            if (FixAt(lnk, Application.ExecutablePath)) AppWin.EdgeLog("자동 실행 바로가기에 " + ARG + " 붙임");
        } catch (Exception ex) { AppWin.EdgeLog("자동 실행 바로가기 고치기 실패 " + ex.Message); }
    }
    // 고쳤으면 true. 없는 파일·우리 exe가 아닌 바로가기·이미 붙은 것은 그대로 둔다
    public static bool FixAt(string lnk, string exe) {
        if (!File.Exists(lnk)) return false;
        object sh = null, s = null;
        try {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            sh = Activator.CreateInstance(t);
            s = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
            string target = Get(s, "TargetPath");
            if (target == "" || !string.Equals(Path.GetFullPath(target), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase)) return false;
            if (Get(s, "Arguments") == ARG) return false;
            s.GetType().InvokeMember("Arguments", System.Reflection.BindingFlags.SetProperty, null, s, new object[] { ARG });
            s.GetType().InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, s, null);
            return true;
        } finally {
            if (s != null) Marshal.FinalReleaseComObject(s);
            if (sh != null) Marshal.FinalReleaseComObject(sh);
        }
    }
    public static string Get(object s, string prop) {
        return (s.GetType().InvokeMember(prop, System.Reflection.BindingFlags.GetProperty, null, s, null) as string) ?? "";
    }
}

// ── 새 문의 소리(4판 10-10, 유성 픽 「B 띵동」) ─────────────────
//   파일이 아니라 **코드로 만든다**: 3판 업데이트는 exe·아이콘·DLL만 바꿔 끼워(`Upd.DestOf`) 새 소리 파일을 못 실어 나른다.
//   식 = prototype/19_문의알리미_1c마무리_계획_프리뷰.html 「들어 보기」와 같다(사인 + 2배음 0.12, 어택 4ms, 지수 감쇠, 정점 0.5로 맞춤).
//   크기는 윈도우 볼륨을 따른다. 재생은 비동기(SoundPlayer.Play) — 알약이 멈추지 않는다.
static class Chime {
    public const int SR = 44100;
    public const double LEN = 1.0, ATTACK = 0.004, H2 = 0.12, PEAK = 0.5, FADE = 0.06;
    public static readonly double[][] NOTES = { new double[] { 1318.51, 0.00, 0.14 }, new double[] { 1046.50, 0.16, 0.30 } };   // {주파수 Hz, 시작 초, 감쇠 초}
    static System.Media.SoundPlayer player;
    public static short[] Samples() {
        int n = (int)Math.Ceiling(LEN * SR);
        var acc = new double[n];
        foreach (double[] no in NOTES) {
            int s0 = (int)Math.Floor(no[1] * SR);
            for (int i = s0; i < n; i++) {
                double t = (i - s0) / (double)SR;
                double env = t < ATTACK ? t / ATTACK : Math.Exp(-(t - ATTACK) / no[2]);
                acc[i] += env * (Math.Sin(2 * Math.PI * no[0] * t) + H2 * Math.Sin(4 * Math.PI * no[0] * t));
            }
        }
        double pk = 0; foreach (double v in acc) pk = Math.Max(pk, Math.Abs(v));
        var o = new short[n];
        for (int i = 0; i < n; i++) o[i] = (short)Math.Round(pk > 0 ? acc[i] / pk * PEAK * 32767 : 0);
        // 끝 0.06초는 0으로 줄인다 — 1.0초에서 감쇠 중인 음을 그냥 자르면 스피커에서 「딸깍」이 난다
        int fade = (int)(FADE * SR);
        for (int i = 0; i < fade && i < n; i++) o[n - 1 - i] = (short)Math.Round(o[n - 1 - i] * (i / (double)fade));
        return o;
    }
    public static byte[] Wav() {
        short[] s = Samples();
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + s.Length * 2); w.Write(Encoding.ASCII.GetBytes("WAVE"));
        w.Write(Encoding.ASCII.GetBytes("fmt ")); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(SR); w.Write(SR * 2); w.Write((short)2); w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data")); w.Write(s.Length * 2);
        foreach (short v in s) w.Write(v);
        w.Flush();
        return ms.ToArray();
    }
    public static void Play() {
        try {
            if (player == null) { player = new System.Media.SoundPlayer(new MemoryStream(Wav())); player.Load(); }
            player.Play();
        } catch (Exception ex) { AppWin.EdgeLog("소리 실패 " + ex.Message); }
    }
}

// ── 문의 알림 계산(4판 10-10) — 창·소리를 건드리지 않는 순수 계산만. `--logic`이 그대로 불러 검사한다 ──
//   정본 = 디자인 원칙 §4.18(두 번 흔들림 5px·알약 왼쪽 위에서 피어남) + prototype/문의창_디자인5차_프리뷰.html 실값.
static class Alert {
    // 두 번 흔들림 = 5차 `@keyframes shake` 그대로(1.18초, 사이 0.18초 쉼). {진행 비율, CSS px}
    public const int SHAKE_MS = 1180;
    public static readonly double[][] SHAKE = {
        new double[] { 0, 0 }, new double[] { .08, -5 }, new double[] { .17, 5 }, new double[] { .25, -3 }, new double[] { .34, 3 }, new double[] { .42, 0 },
        new double[] { .58, 0 }, new double[] { .66, -5 }, new double[] { .74, 5 }, new double[] { .83, -3 }, new double[] { .91, 3 }, new double[] { 1, 0 } };
    public static double ShakeAt(double p) {
        if (p <= 0 || p >= 1) return 0;
        for (int i = 1; i < SHAKE.Length; i++) {
            if (p <= SHAKE[i][0]) {
                double a = SHAKE[i - 1][0], b = SHAKE[i][0], f = (p - a) / (b - a);
                return SHAKE[i - 1][1] + (SHAKE[i][1] - SHAKE[i - 1][1]) * f;
            }
        }
        return 0;
    }
    // CSS cubic-bezier(x1,y1,x2,y2) — 시간 비율 x에서의 진행 값. x(t)가 단조라 이분법으로 t를 찾는다.
    public static double Bezier(double x1, double y1, double x2, double y2, double x) {
        if (x <= 0) return 0;
        if (x >= 1) return 1;
        double lo = 0, hi = 1, t = x;
        for (int i = 0; i < 40; i++) {
            double cx = Bz(x1, x2, t);
            if (Math.Abs(cx - x) < 1e-7) break;
            if (cx < x) lo = t; else hi = t;
            t = (lo + hi) / 2;
        }
        return Bz(y1, y2, t);
    }
    static double Bz(double a, double b, double t) { double u = 1 - t; return 3 * u * u * t * a + 3 * u * t * t * b + t * t * t; }
    // 판정표(정본 = 계획 프리뷰 §3 「언제 울리나」) — **몸 상태만** 거른다. 출근 중·역할·3분 같은 정책은 웹(알약 페이지)이 정해 want로 보낸다.
    //   visible=false(전체 화면이라 알약이 숨음) → 아무것도 / 앱 창이 맨 앞(보고 있음) → 흔들림만 / 패널 펼침(키패드 누르는 중) → 소리만
    public static void Decide(bool wantSound, bool wantPeek, bool wantShake, bool visible, bool expanded, bool appFront, out bool sound, out bool peek, out bool shake) {
        sound = wantSound && visible && !appFront;
        peek = wantPeek && visible && !expanded && !appFront;
        shake = wantShake && visible && !expanded;
    }
    // 6판(11-04 늦은 퇴근 C안): 4시간 물음이 알약 자리에서 커진다(폰 앱이 열리듯 — 유성 「핸드폰 어플을 눌렀을 때 켜지는 모션처럼」).
    //   아래·왼쪽 모서리를 붙잡고 창이 자란다(평소 펼침과 같은 기준점). 곡선 = 프리뷰 .wpanel.g1 실값 cubic-bezier(.2,.9,.25,1) .44s.
    public const int GROW_MS = 440;
    public static Rectangle GrowRect(Size from, Size to, int left, int bottom, double p) {
        double e = p <= 0 ? 0 : (p >= 1 ? 1 : Bezier(.2, .9, .25, 1, p));
        int w = Math.Max(1, (int)Math.Round(from.Width + (to.Width - from.Width) * e));
        int h = Math.Max(1, (int)Math.Round(from.Height + (to.Height - from.Height) * e));
        return new Rectangle(left, bottom - h, w, h);
    }
    // 미리보기 카드 = CSS 260×62(5차 .peek 폭 + 두 줄). 알약 왼쪽 위에 GAP만큼 띄워 붙인다.
    //   위에 자리가 없으면(작업 표시줄이 위에 있거나 알약을 위로 옮김) 아래로, 오른쪽이 넘치면 안으로 민다.
    public const int PEEK_W = 260, PEEK_H = 62;
    public static Rectangle PeekRect(Rectangle pill, Size peek, Rectangle work, int gap, out bool above) {
        int x = pill.Left, y = pill.Top - gap - peek.Height;
        above = true;
        if (y < work.Top) { y = pill.Bottom + gap; above = false; }
        if (x + peek.Width > work.Right) x = work.Right - peek.Width;
        if (x < work.Left) x = work.Left;
        return new Rectangle(x, y, peek.Width, peek.Height);
    }
}

// ── `근태위젯.exe --logic` = 위 계산의 자가 검사(4판 10-10) ───────
//   tests/위젯알림.test.js가 **실제로 만든 exe**로 부른다(정규식 검사는 계산 결과를 못 본다). 창·뮤텍스·저장소 0 — 출력만.
static class Logic {
    static int fails = 0;
    static Stream outS;
    // 표준 출력에 **UTF-8 바이트를 직접** 쓴다 — 창 프로그램(winexe)은 콘솔이 없어 Console.OutputEncoding이 안 먹고 949로 깨졌다(10-10 실측)
    static void Ok(string name, bool cond) {
        if (!cond) fails++;
        try {
            if (outS == null) outS = Console.OpenStandardOutput();
            byte[] b = Encoding.UTF8.GetBytes((cond ? "PASS " : "FAIL ") + name + "\n");
            outS.Write(b, 0, b.Length); outS.Flush();
        } catch (Exception) { }
    }
    static bool Near(double a, double b) { return Math.Abs(a - b) < 1e-6; }
    // 자동 실행 검사용 — 설치기 MakeLnk처럼 인자 없는 바로가기를 만들고, 인자를 다시 읽는다
    static void MakeLnk(string path, string target) {
        Type t = Type.GetTypeFromProgID("WScript.Shell");
        object sh = Activator.CreateInstance(t);
        object s = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { path });
        s.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, s, new object[] { target });
        s.GetType().InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, s, null);
        Marshal.FinalReleaseComObject(s); Marshal.FinalReleaseComObject(sh);
    }
    static string LnkArgs(string path) {
        Type t = Type.GetTypeFromProgID("WScript.Shell");
        object sh = Activator.CreateInstance(t);
        object s = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { path });
        string a = AutoRun.Get(s, "Arguments");
        Marshal.FinalReleaseComObject(s); Marshal.FinalReleaseComObject(sh);
        return a;
    }
    public static int Run() {
        Ok("흔들림 0%·42%·58%·100% = 0", Near(Alert.ShakeAt(0), 0) && Near(Alert.ShakeAt(.42), 0) && Near(Alert.ShakeAt(.58), 0) && Near(Alert.ShakeAt(1), 0));
        Ok("흔들림 8%·66% = -5px, 17%·74% = +5px", Near(Alert.ShakeAt(.08), -5) && Near(Alert.ShakeAt(.66), -5) && Near(Alert.ShakeAt(.17), 5) && Near(Alert.ShakeAt(.74), 5));
        Ok("흔들림 25%·83% = -3px, 34%·91% = +3px", Near(Alert.ShakeAt(.25), -3) && Near(Alert.ShakeAt(.83), -3) && Near(Alert.ShakeAt(.34), 3) && Near(Alert.ShakeAt(.91), 3));
        Ok("흔들림 사이 쉼(50% = 0)", Near(Alert.ShakeAt(.5), 0));
        Ok("흔들림 4% = -2.5px(사이는 이어진다)", Near(Alert.ShakeAt(.04), -2.5));
        double mx = 0; for (int i = 0; i <= 1000; i++) mx = Math.Max(mx, Math.Abs(Alert.ShakeAt(i / 1000.0)));
        Ok("흔들림 폭은 5px를 안 넘는다", mx <= 5 + 1e-9 && mx >= 5 - 1e-9);
        bool s, p, k;
        Alert.Decide(true, true, true, true, false, false, out s, out p, out k); Ok("판정: 평소 = 소리·미리보기·흔들림", s && p && k);
        Alert.Decide(true, true, true, true, false, true, out s, out p, out k); Ok("판정: 앱 창 맨 앞 = 흔들림만", !s && !p && k);
        Alert.Decide(true, true, true, true, true, false, out s, out p, out k); Ok("판정: 패널 펼침 = 소리만", s && !p && !k);
        Alert.Decide(true, true, true, false, false, false, out s, out p, out k); Ok("판정: 전체 화면(숨김) = 아무것도", !s && !p && !k);
        Alert.Decide(false, true, true, true, false, false, out s, out p, out k); Ok("판정: 웹이 소리를 안 원하면(3분 지남) 소리 없음", !s && p && k);
        Alert.Decide(false, false, false, true, false, false, out s, out p, out k); Ok("판정: 웹이 아무것도 안 원하면 아무것도", !s && !p && !k);
        bool above;
        Rectangle r = Alert.PeekRect(new Rectangle(1000, 1000, 120, 34), new Size(260, 62), new Rectangle(0, 0, 1920, 1040), 8, out above);
        Ok("미리보기: 알약 왼쪽 위 8px 위(왼쪽 끝 맞춤)", above && r.Left == 1000 && r.Bottom == 1000 - 8);
        r = Alert.PeekRect(new Rectangle(1000, 20, 120, 34), new Size(260, 62), new Rectangle(0, 0, 1920, 1040), 8, out above);
        Ok("미리보기: 위에 자리가 없으면 알약 아래", !above && r.Top == 20 + 34 + 8);
        r = Alert.PeekRect(new Rectangle(1800, 1000, 100, 34), new Size(260, 62), new Rectangle(0, 0, 1920, 1040), 8, out above);
        Ok("미리보기: 오른쪽이 넘치면 화면 안으로", r.Right == 1920);
        r = Alert.PeekRect(new Rectangle(-50, 1000, 100, 34), new Size(260, 62), new Rectangle(0, 0, 1920, 1040), 8, out above);
        Ok("미리보기: 왼쪽이 넘치면 화면 안으로", r.Left == 0);
        Ok("피어나기 곡선: 0 → 0, 1 → 1", Near(Alert.Bezier(.3, 1.35, .5, 1, 0), 0) && Near(Alert.Bezier(.3, 1.35, .5, 1, 1), 1));
        double over = 0; for (int i = 0; i <= 200; i++) over = Math.Max(over, Alert.Bezier(.3, 1.35, .5, 1, i / 200.0));
        Ok("피어나기 곡선: 살짝 넘쳤다 돌아온다(1.0 초과, 1.2 미만)", over > 1.0 && over < 1.2);
        bool mono = true; double prev = -1; for (int i = 0; i <= 200; i++) { double v = Alert.Bezier(.25, .1, .25, 1, i / 200.0); if (v < prev - 1e-9) mono = false; prev = v; }
        Ok("사라짐 곡선(ease): 되돌아가지 않는다", mono);
        // 6판 커지기(늦은 퇴근 물음) — 아래·왼쪽 모서리 그대로, 처음 = 알약, 끝 = 패널, 사이는 줄지 않고 자란다
        Size gf = new Size(110, 34), gt = new Size(236, 178);
        Rectangle g0 = Alert.GrowRect(gf, gt, 1500, 1000, 0), g1 = Alert.GrowRect(gf, gt, 1500, 1000, 1), gh = Alert.GrowRect(gf, gt, 1500, 1000, .5);
        Ok("커지기: 처음 = 알약 크기", g0.Width == 110 && g0.Height == 34);
        Ok("커지기: 끝 = 패널 크기", g1.Width == 236 && g1.Height == 178);
        Ok("커지기: 아래·왼쪽 모서리는 그대로", g0.Left == 1500 && g1.Left == 1500 && gh.Left == 1500 && g0.Bottom == 1000 && g1.Bottom == 1000 && gh.Bottom == 1000);
        bool grows = true; int pw = 0, ph = 0;
        for (int i = 0; i <= 20; i++) { Rectangle gi = Alert.GrowRect(gf, gt, 0, 1000, i / 20.0); if (gi.Width < pw || gi.Height < ph) grows = false; pw = gi.Width; ph = gi.Height; }
        Ok("커지기: 사이에 줄었다 커지지 않는다", grows);
        Ok("커지기: 절반 시점엔 이미 대부분(빠르게 열리고 천천히 멈춤)", gh.Height > 34 + (178 - 34) * .7);
        byte[] w = Chime.Wav();
        Ok("소리: RIFF/WAVE 머리", Encoding.ASCII.GetString(w, 0, 4) == "RIFF" && Encoding.ASCII.GetString(w, 8, 4) == "WAVE");
        Ok("소리: 44.1kHz 모노 16비트 1.0초", BitConverter.ToInt32(w, 24) == 44100 && BitConverter.ToInt16(w, 22) == 1 && BitConverter.ToInt16(w, 34) == 16 && BitConverter.ToInt32(w, 40) == 44100 * 2);
        short[] sm = Chime.Samples(); int pk = 0; foreach (short v in sm) pk = Math.Max(pk, Math.Abs((int)v));
        Ok("소리: 정점 = 절반 크기(" + pk + ")", pk >= 16300 && pk <= 16384);
        Ok("소리: 두 번째 음은 0.16초에 시작(그 전엔 첫 음만 감쇠 중)", Math.Abs((int)sm[(int)(0.155 * Chime.SR)]) < 16384 * 0.4);
        Ok("소리: 끝은 거의 조용(딸깍 없음)", Math.Abs((int)sm[sm.Length - 1]) < 400);
        Ok("JSON 문자열: 줄바꿈·따옴표·역슬래시·제어 문자", J.Q("a\"b\\c\nd\re\tf" + (char)1) == "\"a\\\"b\\\\c\\nd\\re\\tf\\u0001\"");
        // 5판 자동 실행 바로가기 — 임시 폴더에 진짜 .lnk를 만들어 실제 WScript.Shell로 고쳐 본다(실제 시작프로그램 폴더는 안 건드림)
        string d = Path.Combine(Path.GetTempPath(), "autorun-" + Guid.NewGuid().ToString("N"));
        try {
            Directory.CreateDirectory(d);
            string me = Application.ExecutablePath, mine = Path.Combine(d, "mine.lnk"), other = Path.Combine(d, "other.lnk");
            MakeLnk(mine, me); MakeLnk(other, Path.Combine(d, "other.exe"));
            Ok("자동 실행: 우리 exe 바로가기에 --startup을 붙인다", AutoRun.FixAt(mine, me) && LnkArgs(mine) == AutoRun.ARG);
            Ok("자동 실행: 이미 붙었으면 다시 안 쓴다", !AutoRun.FixAt(mine, me) && LnkArgs(mine) == AutoRun.ARG);
            Ok("자동 실행: 남의 프로그램 바로가기는 안 건드린다", !AutoRun.FixAt(other, me) && LnkArgs(other) == "");
            Ok("자동 실행: 바로가기가 없으면 조용히 끝", !AutoRun.FixAt(Path.Combine(d, "none.lnk"), me));
        } catch (Exception ex) { Ok("자동 실행: 검사 중 예외 " + ex.GetType().Name + " " + ex.Message, false); }
        finally { try { Directory.Delete(d, true); } catch (Exception) { } }
        return fails == 0 ? 0 : 1;
    }
}

// ══════════════════════════════════════════════════════════════
class Pill : Form {
    WebView2 web;
    NotifyIcon tray;
    System.Windows.Forms.Timer tick;
    AppWin app;
    int pillW = 120, cssH = Cfg.PILL_H;   // ⚠️둘 다 **CSS 픽셀**(페이지가 보낸 값). 창 크기는 PhysSize로 배율을 곱한다
    // 🔴2026-10-09 유성 노트북(125%, DPI 120) 실측: 창은 CSS 값 그대로 70×34 **물리** 픽셀인데 페이지는 125%로 그려져
    //   글자가 오른쪽 아래로 밀리고 잘렸다(키패드 패널도 같은 이유로 잘림). exe가 PerMonitorV2라 배율은 우리가 곱해야 한다.
    //   앱 창(AppWin)은 이미 곱하고 있었고 알약만 빠져 있었다 — 사무실 PC가 100%라 그동안 안 드러났다.
    Size PhysSize(int w, int h) {
        // 핸들이 아직 없으면(생성자) 1배로 — 곧 오는 첫 state가 진짜 배율로 다시 잰다(핸들을 일찍 만들지 않는다)
        uint d = 0; try { if (IsHandleCreated) d = Native.GetDpiForWindow(Handle); } catch (Exception) { }
        float sc = d > 0 ? d / 96f : 1f;
        return new Size((int)Math.Ceiling(w * sc), (int)Math.Ceiling(h * sc));
    }
    bool on = false, dim = false, warn = false, ready = false;
    System.Windows.Forms.Timer trayGuard;   // 트레이 아이콘 재적용(부팅 직후 등록 실패 대비)
    int trayGuardN = 0;
    System.Windows.Forms.Timer navRetry;    // 알약 페이지 재시도(부팅 직후 네트워크 없음 대비)
    int navFails = 0;
    static void Log(string m) { AppWin.EdgeLog(m); }   // 로그는 한 파일에 쌓는다(AppWin이 그 파일의 주인)
    System.Windows.Forms.Timer updTimer, confirmT;   // 업데이트 확인(6시간) · 새 판 확정 마감(3분)
    bool dragging = false;   // 끄는 중엔 1초 틱이 자리를 되돌리지 못하게 막는다(안 그러면 손과 싸운다)
    bool userDrag = false;   // **3초 꾹 눌러 시작한 끌기**일 때만 true — 시스템이 옮긴 것과 구분한다
    int baseW = 0;           // 화면이 알려 준 평소 폭(전화 칸 빼고, 20판 `base`. 0 = 옛 화면이라 모름 → 18판처럼 오른쪽 끝을 맞춘다) — 저절로 자리를 잡을 때 왼쪽 끝은 늘 이 폭으로 정한다(유성 2027-01-02 「왼쪽은 항상 고정이야. 오른쪽으로 길어져야지」)
    bool placed = false;     // 자동 배치를 한 번이라도 했나
    bool expanded = false;   // 패널이 펼쳐져 있나 — 그동안엔 자동 배치가 끼어들지 않는다
    int lastX = -99999, lastY = -99999;   // 마지막으로 계산한 자리 — 같으면 손대지 않는다(알트탭·F11 흔들림 차단)
    string lastBorder = "";
    bool selfEdge = false;   // 윈도우 테두리는 창 전체가 한 색이라 색이 바뀐 칸 둘레에 회색 실금이 남는다 → 화면이 그릴 줄 알면 끈다

    // ── 끌기: 윈도우에 맡기지 않고 **우리가 직접** 옮긴다 ──────────────
    //   07-30 1차엔 `WM_NCLBUTTONDOWN`+`WM_EXITSIZEMOVE`에 맡겼는데 두 가지가 다 어긋났다:
    //     ①`WM_EXITSIZEMOVE`는 사용자가 끌지 않아도 온다(시스템 이동에도) → 엉뚱한 좌표가 저장됐고
    //     ②반대로 우리가 시작한 끌기에서는 안 오는 경우가 있어 **옮겨도 저장이 안 돼 제자리로 돌아왔다**(유성 신고).
    //   마우스를 따라 창을 옮기고 버튼을 놓으면 끝 — 이건 어긋날 구석이 없다.
    System.Windows.Forms.Timer dragTimer;
    Point grabOffset;
    void BeginUserDrag() {
        StopShake();   // 흔들리는 도중 잡으면 흔들림 자리(±5px)가 아니라 제자리에서 끈다
        StopSlide();
        userDrag = true; dragging = true;
        grabOffset = new Point(Cursor.Position.X - Location.X, Cursor.Position.Y - Location.Y);
        if (dragTimer == null) {
            dragTimer = new System.Windows.Forms.Timer();
            dragTimer.Interval = 16;
            dragTimer.Tick += delegate {
                if ((Control.MouseButtons & MouseButtons.Left) == MouseButtons.None) { EndUserDrag(); return; }
                Location = new Point(Cursor.Position.X - grabOffset.X, Cursor.Position.Y - grabOffset.Y);
            };
        }
        dragTimer.Start();
    }
    void EndUserDrag() {
        if (dragTimer != null) dragTimer.Stop();
        if (!userDrag) return;
        userDrag = false; dragging = false;
        Pos.Save(Location.X, Location.Y);   // 놓은 그 자리에 고정(유성 "클릭을 놓으면 고정되게")
        Send("{\"type\":\"dragend\"}");
    }

    // 포커스를 훔치지 않고, Alt+Tab·작업표시줄에도 안 뜬다(알약은 창이 아니라 장식이다)
    protected override CreateParams CreateParams {
        get {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x08000000;  // WS_EX_NOACTIVATE
            cp.ExStyle |= 0x00000080;  // WS_EX_TOOLWINDOW
            return cp;
        }
    }
    protected override bool ShowWithoutActivation { get { return true; } }

    // ── 키보드 잠깐 받기(10판, 2026-12-22 유성 「키보드로도 입력할 수 있게」) ──
    //   알약은 NOACTIVATE라 눌러도 키보드가 안 온다(12-22 실측). 사람이 눌러 비밀번호 화면이 떴을 때만 페이지가 keys를 보내고,
    //   그때만 초점을 받는다. 접히면 쓰던 창으로 돌려준다 — 그사이 다른 창을 눌렀으면(맨 앞이 알약이 아니면) 안 건드린다.
    IntPtr keysBack = IntPtr.Zero; bool keysOn = false;
    void TakeKeys() {
        if (!Visible || !expanded) return;
        try {
            IntPtr f = Native.GetForegroundWindow();
            if (f != Handle) keysBack = f;
            keysOn = true;
            Activate();
            web.Focus();
        } catch (Exception) { }
    }
    void ReturnKeys() {
        if (!keysOn) return;
        keysOn = false;
        IntPtr b = keysBack; keysBack = IntPtr.Zero;
        if (b == IntPtr.Zero || Native.GetForegroundWindow() != Handle || !Native.IsWindowVisible(b) || Native.IsIconic(b)) return;
        Native.SetForegroundWindow(b);
    }

    // ── 밖에서 오는 두 마디 ──────────────────────────────────────
    protected override void WndProc(ref Message m) {
        // ①작업표시줄에 고정한 아이콘을 눌렀다(두 번째 인스턴스가 보내고 스스로 끝난다)
        if (Msg.Show != 0 && m.Msg == Msg.Show) { OnPinClick(); return; }
        // ②탐색기가 작업표시줄을 (다시) 만들었다 → 트레이 아이콘을 다시 넣는다
        if (Msg.TaskbarCreated != 0 && m.Msg == Msg.TaskbarCreated) { Log("TaskbarCreated 수신 — 트레이 재등록"); ReassertTray(); }
        base.WndProc(ref m);
    }

    // 트레이 아이콘을 **다시 넣는다**(멱등 재적용).
    //   ⚠️`NotifyIcon`은 Shell_NotifyIcon이 실패해도 내부 `added` 플래그를 true로 세운다 = 실패를 삼킨다.
    //     그래서 부팅 중 셸이 아직 트레이를 못 만든 시점에 넣었으면 **아이콘이 영영 안 뜨는데 코드는 넣은 줄 안다.**
    //     플래그를 읽어 분기하지 말고 원하는 상태를 다시 만든다 — 24차-2 `TopMost` 캐시 bool과 정확히 같은 처방.
    void ReassertTray() {
        if (tray == null) return;
        try { tray.Visible = false; tray.Visible = true; } catch (Exception) { }
    }

    // 작업표시줄 고정 아이콘을 눌렀을 때 — **항상 무언가는 한다**.
    //   구판은 두 번째 인스턴스가 뮤텍스에 막혀 조용히 죽어서 "눌러도 아무 일 없음"이었다(현아쌤에겐 고장과 같다).
    //   이제 이 한 번의 클릭이 ①알약을 보이게 ②맨 위로 ③트레이 아이콘 되살리기 ④제자리로 ⑤근태 앱 열기를 한다.
    void OnPinClick() {
        Log("고정 아이콘 클릭 — 이미 실행 중");
        try {
            if (!Visible) Visible = true;
            Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            ReassertTray();
            if (!dragging && !expanded) { placed = false; Reposition(); }   // 화면 밖으로 밀렸으면 이 클릭이 구조 신호
            OpenApp(Cfg.APP_URL);   // Env가 아직 없으면 조용히 무시된다(부팅 중이면 알약이 곧 뜬다)
        } catch (Exception) { }
    }

    public static CoreWebView2Environment Env;   // 알약·앱 창이 **같은 프로필**을 공유해야 로그인·서비스워커가 함께 산다

    public Pill() {
        Text = Cfg.PILL_TITLE;   // 화면엔 안 보인다(테두리 없는 창) — 두 번째 인스턴스가 우리를 찾는 이름
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.White;
        ClientSize = PhysSize(pillW, Cfg.PILL_H);
        // 모니터를 옮겨 배율이 바뀌면(PerMonitorV2) 같은 CSS 크기를 새 배율로 다시 잰다 — 페이지는 크기가 안 바뀌어서 다시 안 보낸다
        DpiChanged += delegate { BeginInvoke((MethodInvoker)delegate { StopShake(); EndGrow(); StopSlide(); int b = Location.Y + Height; ClientSize = PhysSize(pillW, cssH); Location = new Point(Location.X, b - Height); placed = false; FitWeb(); }); };

        web = new WebView2();
        web.Dock = DockStyle.Fill;
        web.DefaultBackgroundColor = Color.White;   // 투명 불가(알파 0/255만) — 흰색 고정
        Controls.Add(web);
        web.CoreWebView2InitializationCompleted += OnWebReady;

        BuildTray();

        tick = new System.Windows.Forms.Timer();
        tick.Interval = 1000;
        tick.Tick += OnTick;

        Load += delegate {
            ApplyCorner();
            ApplyBorder();
            Reposition();
            tick.Start();
            Log("── 시작 (부팅 후 " + Boot.UpSec + "초 · 판 " + Cfg.SHELL_VER + (Cfg.Test ? " · 시험판" : "") + ")");
            if (!Cfg.Test) Names.Fix();   // 옛 바로가기 이름 「생각공작소 근태」 → 「생각공작소」(재설치 없이, 4판)
            if (!Cfg.Test) AutoRun.Fix();   // 자동 실행 바로가기에 --startup(재설치 없이, 5판) — 이름을 고친 뒤라야 새 이름을 찾는다
            // 자동 업데이트 확인: 켠 뒤 3분(부팅 직후 네트워크·CPU를 피함), 그 뒤 6시간마다. 시험판은 안 한다(자기 폴더를 바꿔 끼우면 안 됨)
            if (!Cfg.Test) {
                updTimer = new System.Windows.Forms.Timer();
                updTimer.Interval = 3 * 60 * 1000;
                updTimer.Tick += delegate { updTimer.Interval = 6 * 60 * 60 * 1000; Upd.CheckAsync(); };
                updTimer.Start();
            }
            // 막 새 판으로 바뀌었다 → 3분 안에 알약이 떠야(ready) 확정. 못 뜨면 옛 판으로
            if (Upd.Unconfirmed()) {
                Log("새 판 첫 실행 — 알약이 뜨면 확정");
                confirmT = new System.Windows.Forms.Timer();
                confirmT.Interval = 3 * 60 * 1000;
                confirmT.Tick += delegate { confirmT.Stop(); if (Upd.Unconfirmed()) Upd.Rollback("3분 안에 알약이 안 뜸"); };
                confirmT.Start();
            }
            // 부팅 직후엔 셸이 트레이를 만드는 중일 수 있다 → 두 번 더 넣어 본다(이미 있으면 그대로 다시 들어갈 뿐).
            //   `TaskbarCreated` 수신이 본선이고 이건 그 신호를 놓쳤을 때의 백스톱이다.
            trayGuard = new System.Windows.Forms.Timer();
            trayGuard.Interval = 8000;
            trayGuard.Tick += delegate {
                trayGuardN++;
                ReassertTray();
                if (trayGuardN >= 2) { trayGuard.Stop(); return; }
                trayGuard.Interval = 45000;
            };
            trayGuard.Start();
            // ⚠️환경 생성은 **폼이 뜬 뒤에** 시작한다 — Application.Run 전에는 WinForms 동기화 컨텍스트가
            //   없어 FromCurrentSynchronizationContext()가 터진다. 여기선 BeginInvoke로 UI 스레드에 되돌린다.
            string dataDir = Path.Combine(Cfg.DataDir(), "web");
            CoreWebView2Environment.CreateAsync(null, dataDir, null).ContinueWith(
                delegate (System.Threading.Tasks.Task<CoreWebView2Environment> t) {
                    if (IsDisposed) return;
                    try {
                        BeginInvoke((MethodInvoker)delegate {
                            if (t.IsFaulted || t.Result == null) {
                                MessageBox.Show("WebView2 런타임을 찾지 못했어요.\n엣지가 설치돼 있는지 확인해 주세요.", Cfg.Title);
                                Application.Exit();
                                return;
                            }
                            Env = t.Result;
                            web.EnsureCoreWebView2Async(Env);
                            // 🔧진단 전용: `diag-open.txt`가 있으면 시작 직후 앱 창을 한 번 연다(주입 로그를 채우기 위함).
                            //   마커는 바로 지운다 = 평소 동작에 영향 0. 진단이 끝나면 이 블록도 지운다.
                            try {
                                string mk = Path.Combine(Cfg.DataDir(), "diag-open.txt");
                                if (File.Exists(mk)) {
                                    File.Delete(mk);
                                    var dt = new System.Windows.Forms.Timer();
                                    dt.Interval = 2500;
                                    dt.Tick += delegate { dt.Stop(); OpenApp(Cfg.APP_URL); };
                                    dt.Start();
                                }
                            } catch (Exception) { }
                        });
                    } catch (Exception) { }
                });
        };
    }

    void Quit() {   // 스케줄표에 적던 글이 있으면 담고 나서 끈다(12판)
        MethodInvoker off = delegate { tray.Visible = false; Application.Exit(); };
        MethodInvoker go = delegate { if (SchedOpen) sched.CloseThen(off); else off(); };
        if (CardBusy) card.FlushThen(go); else go();   // 17판: 전화 카드에 적던 메모를 저장하고(4초까지)
    }

    void BuildTray() {
        var menu = new ContextMenu();
        menu.MenuItems.Add(new MenuItem("근태 열기", delegate { OpenApp(Cfg.APP_URL); }));
        menu.MenuItems.Add(new MenuItem("근태 닫기", delegate { if (app != null && !app.IsDisposed) app.FadeClose(); }));   // 다른 닫는 길(퇴근·알약)과 같은 페이드
        menu.MenuItems.Add(new MenuItem("관리자", delegate { OpenApp(Cfg.APP_ADMIN_URL); }));
        menu.MenuItems.Add(new MenuItem("-"));
        menu.MenuItems.Add(new MenuItem("제자리로", delegate { Pos.Clear(); placed = false; Reposition(); }));   // 옮긴 자리를 잊고 트레이 옆으로
        menu.MenuItems.Add(new MenuItem("다시 읽기", delegate { if (web.CoreWebView2 != null) web.CoreWebView2.Navigate(Cfg.Bust(Cfg.PILL_URL)); }));   // Reload는 같은 URL이라 HTTP 캐시를 탈 수 있다 — 새 buster로 확정 신선
        menu.MenuItems.Add(new MenuItem("-"));
        menu.MenuItems.Add(new MenuItem("로그아웃", delegate {
            Session.Clear(); PushAuth();
        }));
        menu.MenuItems.Add(new MenuItem("끝내기", delegate { Quit(); }));
        // 시험판에만 — 문의가 실제로 안 와도 4판 알림을 눈·귀로 확인한다(글은 데모 문장, 판정은 진짜와 같은 OnNotify를 탄다)
        if (Cfg.Test) {
            menu.MenuItems.Add(new MenuItem("-"));
            menu.MenuItems.Add(new MenuItem("시험: 새 문의", delegate { OnNotify(TEST_NEW); }));
            menu.MenuItems.Add(new MenuItem("시험: 3분 지남", delegate { OnNotify(TEST_LATE); }));
            menu.MenuItems.Add(new MenuItem("시험: 앱 열기(닫지 않음)", delegate { ShowApp(); }));
        }
        tray = new NotifyIcon();
        tray.Icon = (trayOff != null ? trayOff : (trayOff = MakeIcon(false)));   // 시작=미출근(조회 전엔 회색이 정직)
        tray.Text = Cfg.Title;   // D12 — 근태만이 아니라 문의도 받는 「생각공작소 프로그램」(내부 이름·폴더는 유지)
        tray.ContextMenu = menu;
        tray.Visible = true;
        Program.BeforeExit = delegate { try { tray.Visible = false; } catch (Exception) { } };
        // 알약을 못 찾거나 화면 밖으로 나갔을 때의 탈출 해치 — 트레이 더블클릭으로 앱을 연다
        tray.DoubleClick += delegate { OpenApp(Cfg.APP_URL); };
    }

    // 트레이·앱 창 아이콘 = **상태로 말한다**(유성 픽 08-01·정정 3건 반영):
    //   출근 중=A 초록 체크(단색 green600 — 그라데이션 뺌) / 미출근·퇴근 후·휴무=회색 C(열린 호 — "로딩하는 것처럼").
    //   원 지름=캔버스의 98%(생각공작소 로고 실측 98.0%에 맞춤 — pdfpng와 통일, 유성 08-01).
    //   ⚠️**GDI로 직접 그리지 않고 ico 파일을 읽는다** — GDI+는 투명 배경 위 안티앨리어싱에서 검은 프린지를
    //     만든다(유성 "얇은 테두리가 픽셀로 나와서 안티에일리징 안 먹은 느낌"). ico(브라우저 렌더 PNG)는 알파가 깨끗하다.
    //   지각(warn)은 따로 색을 주지 않는다 — 실시간 경고 0(확정 결정).
    static Icon trayOn, trayOff;
    static Icon MakeIcon(bool working) {
        try {
            string dir = Path.GetDirectoryName(Application.ExecutablePath);
            string f = Path.Combine(dir, working ? "근태위젯.ico" : "근태위젯_off.ico");
            if (File.Exists(f)) return new Icon(f, 32, 32);   // 멀티사이즈 ico에서 32px 엔트리
        } catch (Exception) { }
        // 폴백(ico가 없을 때만) — 단색 근사. 프린지가 남지만 아이콘이 아예 없는 것보단 낫다.
        //   미출근도 원은 초록(유성 08-01 재정정 "회색이 우리 어플 같지 않다") — 구분은 체크 vs 로딩 호.
        var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp)) {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using (var b = new SolidBrush(ColorTranslator.FromHtml("#3a8a5f"))) g.FillEllipse(b, 0, 0, 31, 31);
            if (working) {
                using (var p = new Pen(Color.White, 5f)) {
                    p.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                    p.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                    p.LineJoin = System.Drawing.Drawing2D.LineJoin.Round;
                    g.DrawLines(p, new Point[] { new Point(9, 17), new Point(14, 22), new Point(23, 11) });
                }
            } else {
                using (var p = new Pen(Color.White, 5.5f)) {
                    p.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                    p.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                    g.DrawArc(p, 8f, 8f, 15f, 15f, -90f, 252f);
                }
            }
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
    // ❌**작업 표시줄 고정 아이콘을 상태에 따라 바꾸는 것 = 2026-08-06 실패로 확정, 재시도 금지.**
    //   시도한 것: 상태가 바뀔 때 고정 lnk의 `IconLocation`을 바꿔 쓰고 `SHChangeNotify`로 탐색기에 알림.
    //   결과: **파일은 정확히 바뀌었는데 화면이 안 따라왔다**(로그·lnk 실측 확인 — `IconLocation=근태위젯.ico,0`,
    //     수정 시각까지 도장 시각과 일치). `SHCNE_UPDATEITEM`도 `SHCNE_ASSOCCHANGED`(셸 전체)도 안 먹었다.
    //   원인: 윈도우가 **고정 항목의 아이콘을 자체 캐시로 들고 있고 lnk 변경으로는 안 버린다**(탐색기 재시작·재고정만 반영).
    //   ⇒ 이 자리는 **상태를 못 따라간다**가 결론이고, 그래서 exe 임베드 아이콘을 `_off`(로딩 호)로 둔다 —
    //     따라갈 수 없으면 **기본값이 정직해야** 한다(유성 "기본이 로딩 표시, 출근했을 때만 체크").
    //   상태의 본체는 알약(초록/회색+시간)과 트레이 아이콘(체크↔로딩 호)이 말한다 — 기능 손실은 없다.
    //   재개 조건: 알약을 작업표시줄에 띄우기로 **설계가 바뀌면**(23차 "알약은 창이 아니라 장식" 폐기) 그때는
    //     창 아이콘이 그 자리를 덮으므로 공짜로 된다. 그 전엔 다시 시도하지 말 것.
    void SyncTrayIcon() {
        if (trayOn == null) trayOn = MakeIcon(true);
        if (trayOff == null) trayOff = MakeIcon(false);
        var want = on ? trayOn : trayOff;
        if (tray != null && tray.Icon != want) tray.Icon = want;
        // 작업표시줄(앱 창 버튼)도 같은 상태를 따라간다 — 유성 08-01 "근무전인데 체크표시야":
        //   exe에 박힌 아이콘(정적 A)은 바로가기·설치 폴더 몫이고, 열려 있는 창의 아이콘은 여기서 실시간 교체.
        if (app != null && !app.IsDisposed) { try { app.Icon = want; } catch (Exception) { } }
        if (SchedOpen) { try { sched.Icon = want; } catch (Exception) { } }
    }

    void OnWebReady(object s, CoreWebView2InitializationCompletedEventArgs e) {
        if (!e.IsSuccess) { MessageBox.Show("위젯을 띄우지 못했어요.\n" + e.InitializationException, Cfg.Title); return; }
        var c = web.CoreWebView2;
        c.Settings.AreDefaultContextMenusEnabled = false;
        c.Settings.AreDevToolsEnabled = false;
        c.Settings.IsStatusBarEnabled = false;
        c.Settings.IsZoomControlEnabled = false;
        c.WebMessageReceived += OnMessage;
        c.NavigationCompleted += OnPillNav;
        c.ProcessFailed += delegate (object o, CoreWebView2ProcessFailedEventArgs pe) {
            Log("WebView2 프로세스 죽음: " + pe.ProcessFailedKind);
            BeginInvoke((MethodInvoker)delegate {
                if (pe.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) Program.Relaunch();   // 환경째 죽음 = 새로 켠다
                else { try { web.CoreWebView2.Navigate(Cfg.Bust(Cfg.PILL_URL)); } catch (Exception) { Program.Relaunch(); } }
            });
        };
        c.Navigate(Cfg.Bust(Cfg.PILL_URL));
    }

    // 알약 페이지를 못 받아 왔을 때 — **다시 건다**(2026-08-05 신설).
    //   부팅 직후엔 랜선·와이파이·DNS가 아직 안 붙어 있는 게 정상이다. 구판은 첫 Navigate 한 방이 전부라
    //   그때 실패하면 트레이 '다시 읽기'를 누를 때까지 알약이 그대로 굳었다(현아쌤은 그 메뉴를 모른다).
    //   상주 창이므로 포기하지 않는다 — 30초 간격까지 늘렸다가 계속 두드린다(네트워크가 돌아오면 스스로 산다).
    void OnPillNav(object s, CoreWebView2NavigationCompletedEventArgs e) {
        if (e.IsSuccess) {
            if (navFails > 0) Log("알약 로드 성공 (재시도 " + navFails + "회 만에)");
            navFails = 0;
            if (navRetry != null) navRetry.Stop();
            return;
        }
        navFails++;
        int sec = navFails <= 3 ? 3 : (navFails <= 6 ? 10 : 30);
        Log("알약 로드 실패 " + navFails + "회 — " + sec + "초 뒤 다시");
        if (navRetry == null) {
            navRetry = new System.Windows.Forms.Timer();
            navRetry.Tick += delegate {
                navRetry.Stop();
                if (web.CoreWebView2 != null) web.CoreWebView2.Navigate(Cfg.Bust(Cfg.PILL_URL));
            };
        }
        navRetry.Interval = sec * 1000;
        navRetry.Start();
    }

    void OnMessage(object s, CoreWebView2WebMessageReceivedEventArgs e) {
        string j;
        try { j = e.TryGetWebMessageAsString(); } catch (Exception) { return; }
        if (j == null) return;
        string type = J.Str(j, "type");
        // 알약 쪽 로그가 **하나도 없던 것**이 2026-08-06 진단의 공백이었다(앱 창만 남기고 있었다).
        //   `state`는 초당 여러 번 오므로 뺀다 — 나머지는 드물게 오고 전부 진단 가치가 있다.
        if (type != "state" && type != "glide") Log("알약: " + (type == null ? "(type 없음)" : type) + J.Tail(j, "m"));
        if (type == "ready") { selfEdge = false; lastBorder = ""; ApplyBorder(); wideOk = false; FitWeb(); if (Upd.Unconfirmed()) { if (confirmT != null) confirmT.Stop(); Upd.Confirm(); } ready = true; PushAuth(); SendBoot(); SendCaps(); appOpenSent = false; PushAppState(); WarmPeek(); if (card != null && !card.IsDisposed && !card.Busy) card.Close(); return; }   // 알약을 새로 읽었으면 카드도 새 판으로(알약이 곧 다시 부른다).   // Send는 ready 전엔 조용히 버려진다 → 페이지가 뜬 뒤 현재 상태를 **강제로** 한 번 맞춰준다(새 페이지는 appOpen=false로 시작하므로, 트레이 '다시 읽기'·재시작 포함)
        if (type == "edge") { selfEdge = true; lastBorder = ""; ApplyBorder(); wideOk = J.Bool(j, "glide"); FitWeb(); Send("{\"type\":\"edge-ok\",\"glide\":true}"); return; }   // 18판: 화면이 가장자리 1px을 직접 그린다
        if (type == "diag") return;   // 페이지가 남기고 싶은 한 줄(위에서 이미 기록했다)
        if (type == "open") { ToggleApp(Cfg.APP_URL); return; }
        if (type == "show-app") { ShowApp(); return; }   // 4판: 닫지 않고 열기(받은함 열기·미리보기 누름) — open은 토글이라 열린 창에 보내면 닫힌다
        if (type == "close-app") { if (AppOpen) app.FadeClose(); return; }   // 8판: 알약 「행정앱 닫기」 — 토글이 아니라 닫기만(글자가 말한 그대로)
        if (type == "keys") { TakeKeys(); return; }   // 10판
        if (type == "notify") { OnNotify(j); return; }   // 4판: 새 문의·3분 지남 → 소리·미리보기·두 번 흔들림(판정 = Alert.Decide)
        if (type == "sched") {   // 15판: 알약 맨 오른쪽 칸 → 스케줄표 창(앱을 거치지 않음). 주소에 한 번 쓰는 번호가 있어 로그에 안 쓴다(위 일반 로그의 꼬리는 m뿐). 우리 스케줄표 주소가 아니면 버린다
            string to = J.Str(j, "url");
            if (to != null && SchedWin.Is(to)) { bool fresh = J.Bool(j, "fresh"); BeginInvoke((MethodInvoker)delegate { if (fresh) FreshSched(to, this); else OpenSched(to, this); }); }
            return;
        }
        if (type == "card") { MakeCard(J.Bool(j, "again")); return; }   // 17판: 전화 카드 창을 미리 만들어 둔다(숨은 채). again = 답이 없어 새로
        if (type == "need-auth") { Session.Clear(); return; }
        if (type == "alert") {   // 도장이 실패했을 때 — 위젯은 이미 접혀 있으므로 트레이 풍선으로 알린다
            try { tray.ShowBalloonTip(4000, Cfg.Title, J.Str(j, "msg"), ToolTipIcon.Warning); } catch (Exception) { }
            return;
        }
        if (type == "glide") { SlideAt(J.Int(j, "p", 1000) / 1000.0); Send("{\"type\":\"glide-ok\"}"); return; }   // 화면이 한 장 그릴 때마다 — 창이 칸을 따라간다
        if (type == "drag") { BeginUserDrag(); return; }   // 3초 꾹 누름 → 마우스를 따라 옮긴다
        // 알약에서 퇴근을 찍어 세션이 끝났다 → 열려 있는 앱 창을 지금 닫는다.
        //   앱 창에 심은 후킹은 **그 문서의** localStorage만 본다. 알약은 다른 문서라 그쪽에선 안 보인다
        //   → 이 메시지가 없으면 1초 백스톱 폴링이 발견할 때까지 잠금 화면이 남는다.
        if (type == "locked") { if (app != null && !app.IsDisposed) app.FadeClose(); return; }
        if (type == "state") {
            if (shaking) StopShake();   // 흔들림 자리(±5px)에서 재면 제자리가 밀린다 — 먼저 제자리로
            if (growing) EndGrow();     // 커지는 도중 새 크기가 오면 끝 크기로 먼저 맞추고 이어서 잰다(6판)
            PushAppState();   // 패널을 펼치는 순간의 앱 창 상태로 글자를 맞춘다(1초 틱을 기다리지 않게)
            int w = J.Int(j, "w", pillW);
            int h = J.Int(j, "h", Cfg.PILL_H);
            bool nOn = J.Bool(j, "on"), nWarn = J.Bool(j, "warn"), nDim = J.Bool(j, "dim");
            bool borderChanged = (nOn != on || nWarn != warn || nDim != dim);
            int bw = J.Int(j, "base", 0);
            pillW = Math.Max(60, Math.Min(560, w)); baseW = bw > 0 ? Math.Max(60, Math.Min(560, bw)) : 0;   // 17판: 전화 칸(아이 이름과 시간)까지
            int newH = Math.Max(Cfg.PILL_H, Math.Min(420, h));
            on = nOn; warn = nWarn; dim = nDim;
            if (borderChanged) SyncTrayIcon();   // 트레이도 상태로 말한다(출근=A 초록 체크 / 아니면 회색 링)
            // 패널이 열리면 **아래를 고정한 채 위로 자란다** — 작업표시줄 위에 붙어 있으므로
            //   위로 자라야 알약이 제자리에 있는 것처럼 보인다.
            bool flat = !expanded && newH == Cfg.PILL_H && Visible && !dragging;   // 접힌 채 폭만
            if (!flat) StopSlide();
            int bottom = Location.Y + Height;
            // 6판: 페이지가 grow를 실어 보내면(4시간 물음) 알약 자리에서 0.44초에 걸쳐 커진다 — 접힌 알약에서 펼칠 때만
            bool grow = J.Bool(j, "grow") && !expanded && newH > Cfg.PILL_H && Visible && !dragging;
            Size from = ClientSize;
            expanded = newH > Cfg.PILL_H;
            if (!expanded) ReturnKeys();
            cssH = newH;
            if (grow) StartGrow(from, PhysSize(pillW, newH), Location.X, bottom);
            else {
                Size sz = PhysSize(pillW, newH); Point at;
                if (expanded || dragging || !Spot(sz, out at)) at = new Point(flat && Sliding ? slideTo.X : Location.X, bottom - sz.Height);   // 자리를 못 읽거나 그대로면 왼쪽 끝을 지킨다
                if (flat) SlideTo(new Rectangle(at, sz), J.Bool(j, "calm"), J.Bool(j, "follow")); else { if (expanded) FitWeb(); SetBounds(at.X, at.Y, sz.Width, sz.Height); FitWeb(); }
            }
            if (borderChanged) ApplyBorder();
            // 펼친 동안·끄는 동안엔 자동 배치가 끼어들지 않는다.
            //   ⚠️`dragging` 가드가 없던 구판은, 3초 꾹 눌러 옮기는 **도중에 분이 바뀌면**(글자 폭 변화 → state 전송)
            //     여기서 Reposition이 돌아 알약이 손을 뿌리치고 제자리로 튀었다(1초 틱에는 이미 있던 가드).
            if (grow && !expanded && !dragging) Reposition();
        }
    }

    void Send(string json) {
        if (!ready || web.CoreWebView2 == null) return;
        try { web.CoreWebView2.PostWebMessageAsString(json); } catch (Exception) { }
    }
    void PushAuth() {
        // ⚠️토큰 **값**은 절대 안 남긴다(0-10) — 있고 없고와 사번만.
        Log("auth 보냄: 토큰 " + (Session.Token == "" ? "없음" : "있음") + " · emp=" + (Session.Emp == "" ? "(없음)" : Session.Emp) + " · ready=" + ready);
        Send("{\"type\":\"auth\",\"token\":\"" + J.Esc(Session.Token) + "\",\"emp\":\"" + J.Esc(Session.Emp) + "\"}");
    }
    // 시작 시각을 페이지에 한 번 넘긴다 — 페이지가 서버에 올려 **관리자 화면에서 보이게** 한다.
    //   호스트가 직접 GAS를 부르지 않는 이유: 기기 토큰은 WebView2 저장소에 있고(호스트는 모른다),
    //   네트워크가 늦으면 페이지가 붙을 때까지 들고 있다가 보내야 하는데 그 재시도는 페이지가 이미 잘한다.
    void SendBoot() {
        if (Boot.Sent) return;
        Boot.Sent = true;
        Send("{\"type\":\"boot\",\"up\":" + Boot.UpSec + ",\"at\":\"" + Boot.At.ToString("yyyy-MM-dd HH:mm:ss") + "\",\"v\":" + Cfg.SHELL_VER + "}");   // v = exe 판(관리자 화면에서 PC별 판 확인)
    }
    void Wake() { Send("{\"type\":\"wake\"}"); }
    public void WakePill(string kind) { Send("{\"type\":\"wake\",\"kind\":\"" + J.Esc(kind == null ? "" : kind) + "\"}"); }   // 앱 창이 "도장이 서버에 닿았다"를 알려올 때 — 알약을 지금 다시 읽힌다

    public void OnAppAuth(string token, string emp) {
        if (token == null) token = "";
        if (token == "") Session.Clear(); else Session.Save(token, emp);
        PushAuth();
    }

    // 알약을 다시 누르면 닫힌다 — 앱 창에 ×가 없으므로(유성 "네모 창만") **닫는 길이 보이게** 이걸 둔다.
    //   ESC·트레이 메뉴·헤더 −와 함께 4중. 하나라도 남아야 창에 갇히지 않는다.
    // ⭐26차-11(유성 08-13 "앱이 열린 상태면 '근태 앱 닫기'로 표기되어야 맞음"): 여기는 원래부터 토글이었고
    //   **글자만** 늘 '열기'였다. 라벨과 동작이 각자 판정하면 그 순간 두 진실이 되므로(26차-7·10 부류),
    //   판정식을 `AppOpen` 한 곳으로 모아 토글도 라벨도 **같은 식**을 보게 한다.
    public bool AppOpen { get { return app != null && !app.IsDisposed && !app.IsClosing && app.Visible; } }
    // ⭐26차-12(유성 08-13 실기기): **바뀔 때만 보내되, 1초 틱이 매번 불러 스스로 낫는다.**
    //   원인이 됐던 것=닫는 길마다 따로 알리는 구조였는데 `FormClosed`가 **창이 아직 Dispose 전**이라
    //   AppOpen을 '열림'으로 읽었다(작업표시줄 창닫기·Alt+F4처럼 FadeClose를 안 지나는 길에서만 드러남).
    //   ⇒ 24차-2 최대 수확의 재적용: **플래그를 읽어 분기하지 말고 매번 원하는 상태로 만든다.**
    //   우리가 못 떠올린 경로(크래시·예기치 못한 Dispose)까지 1초 안에 자동 교정된다.
    //   8판: front = 앱 창이 가려지지 않고 보인다 → 알약 글자 「닫기」, 아니면 「열기」(앞으로).
    static readonly uint OwnPid = (uint)Process.GetCurrentProcess().Id;
    bool AppSeen() { try { return AppOpen && !app.IsGone() && !Cover.Covered(app.Handle, OwnPid, SchedOpen ? sched.Handle : IntPtr.Zero); } catch (Exception) { return false; } }
    bool appOpenLast = false, appOpenSent = false, appSeenLast = false;
    public void PushAppState() {
        if (!ready) return;                                     // 페이지가 아직 없다 — ready에서 강제로 다시 부른다
        bool now = AppOpen, seen = AppSeen();
        if (appOpenSent && now == appOpenLast && seen == appSeenLast) return;           // 안 바뀌었으면 조용히(1초마다 불러도 값싸다)
        appOpenSent = true; appOpenLast = now; appSeenLast = seen;
        Send("{\"type\":\"appwin\",\"open\":" + (now ? "true" : "false") + ",\"front\":" + (seen ? "true" : "false") + "}");
    }
    void ToggleApp(string url) {
        if (AppOpen) { app.FadeClose(); return; }
        OpenApp(url);
    }
    public void OpenApp(string url) {
        if (Env == null) return;   // 아직 준비 전 — 다음 클릭에 열린다
        // ⚠️페이드아웃 중인 창은 "닫힌 것"으로 친다 — 그 창을 재사용하면 몇 프레임 뒤 스스로 Close()돼
        //   클릭이 먹히지 않은 것처럼 보인다. 새로 만들고 옛 창은 제 갈 길(Close)을 가게 둔다.
        bool fresh = (app == null || app.IsDisposed || app.IsClosing);
        if (fresh) {
            app = new AppWin(Env, this);
            // ⚠️26차-12: 여기서 `app`을 **비워야** 한다 — FormClosed 시점의 Form은 아직 Dispose 전이라
            //   AppOpen이 '열림'으로 읽힌다(작업표시줄 창닫기로 닫으면 버튼이 '닫기'인 채 굳었다).
            //   단 **자기 창일 때만** 비운다: FadeClose 도중에 새 창이 열리면 `app`은 이미 새 창을 가리키므로
            //   무턱대고 null을 넣으면 살아 있는 새 창의 참조를 죽인다.
            AppWin mine = app;
            mine.FormClosed += delegate { if (app == mine) app = null; Wake(); PushAppState(); };   // 창을 닫으면 즉시 다시 맞춘다(도장 직후가 여기 다 포함) + 버튼 글자도 '열기'로(26차-11)
            app.Show();   // 자리·크기는 AppWin.Load의 PlaceOnOpen()이 정한다(기억 복원 or 중앙)
        }
        // 이미 같은 화면이면 다시 읽지 않는다 — 트레이 '근태 열기'를 또 눌렀다고 보던 화면이 날아가면 안 된다.
        //   (구판은 매번 Navigate + FitToScreen이라 ①화면 상태 소실 ②옮겨둔 창이 중앙·기본크기로 리셋 — 유성 지시 ⑤)
        //   ⚠️단 **관리자는 같은 주소여도 다시 연다** — 관리자 진입은 화면 유지가 아니라 PIN 게이트 재실행이 목적이라
        //     이 가드가 "관리자 → ← → 관리자"에서 두 번째 클릭을 무시하게 만들었다(유성 08-01 실기기 적발 회귀).
        if (app.LastUrl != url || url == Cfg.APP_ADMIN_URL) app.Go(url);
        if (app.WindowState != FormWindowState.Normal) app.WindowState = FormWindowState.Normal;   // 최소화로 열리는 경우가 있었다(실측)
        if (!fresh && app.IsGone()) app.FitToScreen();   // 열려 있는데 화면 밖(모니터 변경 등)일 때만 재배치
        SyncTrayIcon();   // 새 창의 작업표시줄 아이콘을 현재 상태로 — exe 기본(A 체크)이 근무 전에 잠깐 보이지 않게
        app.Activate();
        app.BringToFront();
        PushAppState();   // 어느 경로로 열렸든(알약·트레이·작업표시줄 고정·두 번째 인스턴스) 알약 버튼이 '닫기'가 된다
    }

    // ── 스케줄표 창(12판, 2026-12-29) ──
    //   앱 창과 남남이다: 앱을 닫거나 퇴근해도 남고, 알약 「행정앱 열기, 닫기」도 이 창은 안 건드린다. 주소에 한 번 쓰는 번호가 있어 로그에 안 쓴다.
    SchedWin sched;
    public bool SchedOpen { get { return sched != null && !sched.IsDisposed; } }   // 최소화도 열린 것
    // 15판: 앞 분 것이거나 퇴근으로 끝난 창이 남아 있으면 앞으로 내지 않고 바로 숨긴 뒤, 적던 글을 담게 하고 새로 연다(알약이 fresh로 알려 줌)
    bool swapping = false;
    void FreshSched(string url, Form near) {
        if (Env == null || swapping) return;
        if (!SchedOpen) { NewSched(url, near); return; }
        swapping = true;
        sched.LeaveNow(delegate { swapping = false; NewSched(url, near); });
    }
    public void OpenSched(string url, Form near) {
        if (Env == null || swapping) return;
        if (SchedOpen) {
            SchedWin old = sched;
            old.AskAlive(delegate (bool alive) {   // 열쇠가 끝났거나 못 연 화면은 새 번호로 다시 열어야 풀린다(화면이 「다시 눌러주세요」라고 한다)
                if (sched != old && SchedOpen) return;   // 묻는 사이 다시 열렸다
                if (alive && SchedOpen) { old.Front(); return; }
                if (!old.IsDisposed) old.CloseNow();
                NewSched(url, near);
            });
            return;
        }
        NewSched(url, near);
    }
    void NewSched(string url, Form near) {
        SchedWin w = new SchedWin(Env, url, near != null && !near.IsDisposed ? Screen.FromControl(near) : Screen.FromControl(this));
        sched = w;
        w.FormClosed += delegate { if (sched == w) sched = null; PushAppState(); };
        Log("스케줄표 창 열림");
        w.Show();
        SyncTrayIcon();
        w.Activate();
    }

    // ══ 4판 문의 알림(2026-10-10) ═══════════════════════════════════
    //   정책(출근 중인가·행정인가·새 문의인가 3분 지남인가·보여 줄 글)은 **알약 페이지**가 정해 notify로 보낸다 — 웹은 push 한 번이면 바뀐다.
    //   exe는 **자기만 아는 몸 상태**(알약이 숨었나·패널을 펼쳤나·앱 창이 맨 앞인가)로만 거른다 = Alert.Decide.
    //   ⚠️글(text·title)은 로그에 안 쓴다 — 학부모 문의 내용이 PC 파일(edge.log)에 남는다. 위 일반 로그가 꼬리로 쓰는 칸은 m뿐이라
    //     웹도 글을 m에 싣지 않는다(10-10 계획 「새 발견」).
    const string TEST_NEW = "{\"type\":\"notify\",\"kind\":\"new\",\"sound\":true,\"peek\":true,\"shake\":true,\"title\":\"홈페이지 문의\",\"text\":\"아이가 다음 달부터 오감 수업 받을 수 있을까요?\"}";
    const string TEST_LATE = "{\"type\":\"notify\",\"kind\":\"late\",\"sound\":false,\"peek\":true,\"shake\":true,\"title\":\"홈페이지 문의\",\"text\":\"아이가 다음 달부터 오감 수업 받을 수 있을까요?\"}";
    void OnNotify(string j) {
        string kind = J.Str(j, "kind") ?? "new";
        bool front = AppFront(), sound, pk, sh;
        Alert.Decide(J.Bool(j, "sound"), J.Bool(j, "peek"), J.Bool(j, "shake"), Visible, expanded, front, out sound, out pk, out sh);
        Log("알림 " + kind + ": 소리 " + (sound ? "O" : "X") + " 미리보기 " + (pk ? "O" : "X") + " 흔들림 " + (sh ? "O" : "X")
            + (!Visible ? " (전체 화면이라 숨김)" : (front ? " (앱 창 맨 앞)" : (expanded ? " (패널 펼침)" : ""))));
        if (sound) Chime.Play();
        if (pk) peekTalk = kind == "talk";
        if (pk) ShowPeek(J.Str(j, "title"), J.Str(j, "text"), J.Str(j, "dot") == "green");   // 흔들기 전에 — 미리보기 자리는 알약의 제자리에서 잰다
        if (sh) Shake();
    }
    // 사람이 지금 앱 창을 보고 있나(그 창이 실제 전경 창). 최소화·닫힘·뒤에 깔림 = 아니다
    bool AppFront() {
        try { return AppOpen && app.WindowState != FormWindowState.Minimized && Native.GetForegroundWindow() == app.Handle; } catch (Exception) { return false; }
    }
    // 「닫지 않고 열기, 열려 있으면 앞으로」(4판). 알약 페이지의 받은함 열기·미리보기 누름이 쓴다(open은 토글이라 열린 창에 보내면 닫힌다).
    //   ⚠️주소로 이동하지 않는다 — 열린 창이면 하던 화면(쓰던 휴가 신청 등)을 그대로 두고 앞으로만. 갈 곳은 웹이 정한다
    //     (지금은 att_go 표시를 앱이 1초마다 본다). 행정 앱 구조가 바뀌어도 exe를 다시 배포할 일이 없게(10-10 세션 경계).
    void ShowApp() {
        if (AppOpen) {
            if (app.WindowState == FormWindowState.Minimized) app.WindowState = FormWindowState.Normal;
            if (app.IsGone()) app.FitToScreen();
            app.Activate();
            app.BringToFront();
            PushAppState();
            return;
        }
        OpenApp(Cfg.APP_URL);
    }
    // 알약이 뜰 때마다 「이 exe가 할 줄 아는 것」을 알린다 — boot는 프로세스당 한 번이라 다시 읽기·날짜 넘김 뒤의 페이지는 판을 모른다.
    //   페이지는 이걸 받은 뒤에만 notify·show-app을 쓴다(3판 exe에 보내면 show-app은 무시, open 토글이 창을 닫는 사고).
    void SendCaps() { Send("{\"type\":\"caps\",\"v\":" + Cfg.SHELL_VER + ",\"notify\":true,\"showApp\":true,\"grow\":true,\"sched\":true,\"card\":true}"); }   // grow = 6판(state에 grow를 실으면 알약 자리에서 커짐)

    // ── 두 번 흔들림(원칙 §4.18) — **창 자체를** 움직인다(알약 창은 투명 영역이 없어 웹 CSS로는 못 함, 10-09 실측) ──
    //   흔드는 동안엔 1초 자리 맞추기(OnTick)·크기 변경(state)·끌기가 끼어들지 않고, 끝나면 정확히 처음 자리로 돌아온다.
    bool shaking = false;
    Point shakeBase;
    System.Windows.Forms.Timer shakeT;
    Stopwatch shakeSw;
    void Shake() {
        if (shaking || dragging || expanded || !Visible) return;
        StopSlide(); shaking = true; shakeBase = Location; shakeSw = Stopwatch.StartNew();
        if (shakeT == null) {
            shakeT = new System.Windows.Forms.Timer();
            shakeT.Interval = 15;
            shakeT.Tick += delegate {
                double p = shakeSw.ElapsedMilliseconds / (double)Alert.SHAKE_MS;
                if (p >= 1 || dragging || expanded) { StopShake(); return; }
                Location = new Point(shakeBase.X + (int)Math.Round(Alert.ShakeAt(p) * Dpi()), shakeBase.Y);
            };
        }
        shakeT.Start();
    }
    void StopShake() {
        if (shakeT != null) shakeT.Stop();
        if (!shaking) return;
        shaking = false;
        Location = shakeBase;
        if (Cfg.Test) Log("흔들림 끝 — 제자리 " + Location.X + "," + Location.Y);
    }
    float Dpi() { uint d = 0; try { if (IsHandleCreated) d = Native.GetDpiForWindow(Handle); } catch (Exception) { } return d > 0 ? d / 96f : 1f; }

    // ── 6판 커지기(11-04 늦은 퇴근 C안) — 미리보기 창(PeekWin.Apply)과 같은 방식 ──
    //   페이지는 **다 큰 크기로** 그려 두고(web 크기 고정 + 아래 왼쪽에 붙임) 창만 키운다 → 매 프레임 페이지를 다시 배치하지 않아 부드럽다.
    //   끝나면 web을 다시 창에 맞춘다(Dock Fill). 커지는 동안은 펼친 상태(expanded)라 자리 맞추기·흔들림·업데이트 바꿔 끼우기가 안 끼어든다.
    bool growing = false;
    System.Windows.Forms.Timer growT;
    Stopwatch growSw;
    Size growFrom, growTo;
    int growLeft, growBottom;
    // 접힌 알약의 폭이 바뀔 때(전화가 옴, 이름, 시간) — 왼쪽 끝을 둔 채 오른쪽으로 길어진다(유성 2027-01-02).
    //   전에는 오른쪽으로 먼저 늘어난 뒤 왼쪽으로 옮겨 두 번 튀었다. 안의 화면(WebView2)은 크기를 바꾸면 0.1초쯤 그리기를 멈춘다 →
    //   접힌 알약에서는 늘 가장 넓은 폭으로 깔아 두고 창만 움직인다(FitWeb, 화면이 edge 에 glide 를 실어 보낼 때만)
    bool wideOk = false;
    void FitWeb() {
        if (!wideOk || expanded) { if (web.Dock != DockStyle.Fill) web.Dock = DockStyle.Fill; return; }
        web.Dock = DockStyle.None;
        Rectangle b = new Rectangle(Point.Empty, PhysSize(560, Cfg.PILL_H)); if (web.Bounds != b) web.Bounds = b;
    }
    Glide slide; Rectangle slideFrom, slideTo;
    //   칸이 움직여서 폭이 바뀌면(follow) 시간을 여기서 재지 않는다 — 화면이 보내는 glide 의 p 를 따라간다(시계 하나). 1초 안에 끝이 안 오면 끝 자리로
    bool following = false; System.Windows.Forms.Timer followT;
    bool Sliding { get { return following || (slide != null && slide.On); } }
    void SlideAt(double e) {
        if (!following) return;
        if (e >= 1) { StopSlide(); return; }
        int w = (int)Math.Round(slideFrom.Width + (slideTo.Width - slideFrom.Width) * e);
        SetBounds(slideTo.Right == slideFrom.Right ? slideTo.Right - w : (int)Math.Round(slideFrom.X + (slideTo.X - slideFrom.X) * e), slideTo.Y, w, slideTo.Height);
    }
    void SlideTo(Rectangle to, bool calm, bool follow) {
        if (Sliding && to == slideTo) return;
        if (slide == null) slide = new Glide(this);
        if (calm || (wideOk && !follow) || Math.Abs(to.Width - Width) < 3) { StopSlide(); SetBounds(to.X, to.Y, to.Width, to.Height); return; }   // 다른 칸이 생기거나 사라짐 = 화면이 이미 새 폭이다 → 창도 바로(따로 움직이면 흰 꼬리가 보인다)
        slideFrom = Bounds; slideTo = to;
        if (follow && wideOk) {
            slide.Stop(); following = true;
            if (followT == null) { followT = new System.Windows.Forms.Timer(); followT.Interval = 1000; followT.Tick += delegate { StopSlide(); }; }
            followT.Stop(); followT.Start(); return;
        }
        following = false; if (followT != null) followT.Stop();
        if (!wideOk) { web.Dock = DockStyle.None; web.Location = Point.Empty; web.Size = new Size(Math.Max(slideFrom.Width, to.Width), to.Height); }
        slide.Start(SLIDE_MS, delegate (double p) {
            double e = Alert.Bezier(.35, 0, .2, 1, p); if (p <= 0) e = 0; if (p >= 1) e = 1;
            int w = (int)Math.Round(slideFrom.Width + (slideTo.Width - slideFrom.Width) * e), r0 = slideFrom.Right, x = p >= 1 ? slideTo.X : slideTo.Right == r0 ? r0 - w : (int)Math.Round(slideFrom.X + (slideTo.X - slideFrom.X) * e);
            SetBounds(x, slideTo.Y, w, slideTo.Height);
        }, delegate { FitWeb(); }, wideOk ? 16 : to.Width > slideFrom.Width ? 45 : 0);
    }
    void StopSlide() { if (!Sliding) return; following = false; if (followT != null) followT.Stop(); slide.Stop(); SetBounds(slideTo.X, slideTo.Y, slideTo.Width, slideTo.Height); FitWeb(); }
    const int SLIDE_MS = 200;
    void StartGrow(Size from, Size to, int left, int bottom) {
        if (growT == null) {
            growT = new System.Windows.Forms.Timer();
            growT.Interval = 15;
            growT.Tick += delegate {
                double p = growSw.ElapsedMilliseconds / (double)Alert.GROW_MS;
                if (p >= 1 || dragging) { EndGrow(); return; }
                GrowApply(p);
            };
        }
        growing = true; growFrom = from; growTo = to; growLeft = left; growBottom = bottom;
        web.Dock = DockStyle.None;
        web.Size = to;
        growSw = Stopwatch.StartNew();
        GrowApply(0);
        growT.Start();
        Log("물음 커지기 " + from.Width + "×" + from.Height + " → " + to.Width + "×" + to.Height);
    }
    void GrowApply(double p) {
        Rectangle r = Alert.GrowRect(growFrom, growTo, growLeft, growBottom, p);
        SetBounds(r.X, r.Y, r.Width, r.Height);
        web.Location = new Point(0, r.Height - growTo.Height);   // 아래에 붙인다(위가 먼저 잘려 보이고 자라며 드러남)
    }
    void EndGrow() {
        if (growT != null) growT.Stop();
        if (!growing) return;
        growing = false;
        SetBounds(growLeft, growBottom - growTo.Height, growTo.Width, growTo.Height);
        web.Location = Point.Empty;
        web.Dock = DockStyle.Fill;
    }

    // ── 미리보기 창 — 한 번 만들어 두고 다시 쓴다(WebView2 준비에 1초 안팎이라 첫 문의에서 늦지 않게, 알약이 뜬 8초 뒤 미리 데운다) ──
    PeekWin peek;
    System.Windows.Forms.Timer warmT;
    void WarmPeek() {
        if (warmT != null || Env == null) return;
        warmT = new System.Windows.Forms.Timer();
        warmT.Interval = 8000;
        warmT.Tick += delegate {
            warmT.Stop();
            if (peek != null && !peek.IsDisposed) return;
            try { peek = new PeekWin(Env, this); peek.Warm(); } catch (Exception ex) { Log("미리보기 준비 실패 " + ex.Message); }
        };
        warmT.Start();
    }
    // ── 전화 카드 창(17판, 2027-01-02) — 무엇을 언제 보일지는 카드 화면(attend call/)이 정하고, 여기는 자리, 크기, 키보드만 ──
    CardWin card;
    void MakeCard(bool again) {
        if (Env == null) return;
        if (card != null && !card.IsDisposed) { if (!again) return; try { card.Close(); } catch (Exception) { } }
        try { card = new CardWin(Env, this); card.Warm(); } catch (Exception ex) { card = null; Log("통화 카드 준비 실패 " + ex.Message); }
    }
    bool CardUp { get { return card != null && !card.IsDisposed && card.Up; } }
    bool CardBusy { get { return card != null && !card.IsDisposed && card.Busy; } }
    void CardFollow() { if (CardUp && !shaking) card.Follow(); }
    public Rectangle CardAnchor { get { return new Rectangle(shaking ? shakeBase : Location, Size); } }
    public float CardScale { get { return Dpi(); } }
    public void OnCardShow() { if (peek != null && !peek.IsDisposed) peek.Cancel(); }   // 카드와 미리보기는 같은 자리 — 카드가 먼저
    protected override void OnLocationChanged(EventArgs e) { base.OnLocationChanged(e); CardFollow(); }
    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); CardFollow(); }
    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (card != null && !card.IsDisposed) card.PillSeen(Visible); }   // 전체 화면이면 알약과 같이 숨고 같이 돌아온다

    void ShowPeek(string title, string text, bool green) {   // green = 점 초록(등급 변경 아동, 14판). 문의 = 빨강
        if (Env == null || CardUp) return;
        if (peek == null || peek.IsDisposed) peek = new PeekWin(Env, this);
        float sc = Dpi();
        Size ps = new Size((int)Math.Ceiling(Alert.PEEK_W * sc), (int)Math.Ceiling(Alert.PEEK_H * sc));
        bool above;
        Rectangle r = Alert.PeekRect(new Rectangle(shaking ? shakeBase : Location, Size), ps, Screen.FromControl(this).WorkingArea, (int)Math.Round(Cfg.GAP * sc), out above);
        peek.Pop(r, above, string.IsNullOrEmpty(title) ? "문의" : title, text ?? "", green);
    }
    bool peekTalk;   // 떠 있는 미리보기가 행정 채팅 것 — 누르면 화면이 스케줄표를 연다. 행정앱까지 같이 뜨지 않게
    public void OnPeekClick() {
        Log("미리보기 누름 → 앱 앞으로");
        Send("{\"type\":\"peek-click\"}");   // 갈 곳(받은함 등)은 알약 페이지가 정한다 — 페이지가 att_go를 남기고 show-app을 또 보내도 같은 결과
        if (!peekTalk) ShowApp();
    }

    void OnTick(object s, EventArgs e) {
        // 시험판 전용: 저장소 폴더에 `시험알림.txt`(내용 new 또는 late)를 두면 그 알림을 한 번 낸다 — 트레이 메뉴 없이 Claude가 로그로 먼저 확인하는 길
        if (Cfg.Test) {
            try {
                string mk = Path.Combine(Cfg.DataDir(), "시험알림.txt");
                if (File.Exists(mk)) { string k = File.ReadAllText(mk).Trim(); File.Delete(mk); OnNotify(k == "late" ? TEST_LATE : TEST_NEW); }
            } catch (Exception) { }
        }
        // 새 판이 준비돼 있고 지금 아무도 안 쓰면 바꿔 끼운다(패널 접힘·앱 창 닫힘·끄는 중 아님·손 1분 안 닿음)
        //   스케줄표 창이 열려 있어도 미룬다(12판) — 껐다 켜면 그 창이 통째로 사라진다
        if (Upd.Ready != null && !CardBusy && !expanded && !dragging && !AppOpen && !SchedOpen && IdleMs() > 60000) { Upd.Apply(); return; }   // CardBusy = 카드가 떠 있거나 적던 메모, 보내던 신청폼이 있다
        // 알약이 펼쳐진 채 자리를 비웠으면 접고 바꾼다(11판, 유성 12-22 — 펼쳐 둔 PC가 옛 판에 머물던 것). 접을지는 페이지가 정한다:
        //   찍는 중, 확인하는 중, 늦은 퇴근 물음이면 안 접고 다음 초에 다시 묻는다. 접히면 다음 틱이 위 줄로 바꿔 끼운다.
        if (Upd.Ready != null && !CardBusy && expanded && !dragging && !AppOpen && !SchedOpen && IdleMs() > 60000) Send("{\"type\":\"fold\"}");
        // 자정을 넘겼으면 세션을 버리고 페이지에도 알린다(하루 단위 리셋 — 유성 확정)
        if (Session.RolledOver()) { Session.Clear(); PushAuth(); }
        // ⭐26차-12 백스톱: 앱 창 열림/닫힘을 **매 초 실제 상태로** 다시 맞춘다(바뀌었을 때만 보낸다).
        //   닫는 길이 6개+α라 하나하나 알리는 구조는 언젠가 새는데, 이건 우리가 못 떠올린 경로까지 1초 안에 낫는다.
        //   `TopMost`를 매 초 실제 Z순서로 되돌리는 바로 아래 코드와 같은 사상이다(24차-2).
        PushAppState();
        // 전체화면 게임·발표·집중모드면 감춘다(문서화된 API — 토스트와 z순서 싸움을 하지 않는다)
        int st;
        bool hide = (Native.SHQueryUserNotificationState(out st) == 0)
            && (st == Native.QUNS_RUNNING_D3D_FULL_SCREEN || st == Native.QUNS_PRESENTATION_MODE);
        if (hide == Visible) { Visible = !hide; }
        if (!Visible) return;
        // ⭐항상-위를 **실제 Z순서로** 매 초 되돌린다 — 자리 계산보다 **먼저**, 그리고 펼친 중·끄는 중에도.
        //   속성(`TopMost`)만 보고 판단하면 영영 못 고친다(위 Native 주석 = 유성 "알약이 갑자기 없어졌는데").
        //   이미 맨 위면 윈도우가 사실상 무시하므로 값싸고, 위치·크기·포커스는 안 건드린다.
        if (!TopMost) TopMost = true;
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        if (CardUp) card.KeepTop();
        if (dragging || expanded || shaking) return;   // 끄는 중·펼친 중·흔들리는 중엔 **자리**만 안 건드린다(위 항상-위는 계속 유지)
        // 좌표를 매 초 다시 계산한다 → DPI 변경·해상도 변경·작업표시줄 이동·모니터 착탈을
        //   한 줄도 처리하지 않고 자동 회복한다(부팅 직후 트레이가 아직 안 잡히는 경우 포함).
        Reposition();
    }

    static uint IdleMs() {
        var li = new Native.LASTINPUTINFO(); li.cbSize = (uint)Marshal.SizeOf(typeof(Native.LASTINPUTINFO));
        if (!Native.GetLastInputInfo(ref li)) return 0;
        return unchecked((uint)Environment.TickCount - li.dwTime);
    }
    // 알약을 맨 위로, 그 창은 바로 아래로 — 카드나 미리보기가 위면 그 그림자가 알약의 초록, 빨강을 얼룩지게 어둡게 한다(2027-01-02 잼)
    public void Above(IntPtr h) {
        int f = Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE;
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, f);
        Native.SetWindowPos(h, Handle, 0, 0, 0, 0, f);   // 알약 바로 아래에 끼움(맨 위로 올렸다 내리면 매 초 그림자가 깜빡인다)
    }
    void ApplyCorner() {
        int pref = Native.DWMWCP_ROUND;
        Native.DwmSetWindowAttribute(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, 4);
    }
    void ApplyBorder() {
        // COLORREF = 0x00BBGGRR. 근무 중 green600 / 지각 warn / 그 외 g300. 휴무일은 더 흐리게.
        int rgb = on ? 0x3A8A5F : (warn ? 0xF5A623 : 0xD1D6DB);
        if (dim) rgb = 0xE5E8EB;
        string sig = selfEdge ? "self" : rgb.ToString() + (dim ? "d" : "");
        if (sig == lastBorder) return;
        lastBorder = sig;
        int bgr = selfEdge ? Native.DWM_NONE : ((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF);
        Native.DwmSetWindowAttribute(Handle, Native.DWMWA_BORDER_COLOR, ref bgr, 4);
    }

    void Reposition() {
        Point p;
        if (Sliding || !Spot(Size, out p)) return;
        if (Location != p) Location = p;
    }
    // 그 크기의 알약이 있을 자리. false = 전과 같거나 못 읽음(그대로 둔다)
    bool Spot(Size sz, out Point at) {
        at = Location; int Width = sz.Width, Height = sz.Height;
        // 유성이 직접 옮긴 자리가 있으면 그대로 존중한다(3초 꾹 눌러 이동 → 놓으면 고정).
        //   단 화면 밖으로 나갔으면(모니터를 뺐다든지) 조용히 틀리지 말고 자동 배치로 되돌린다.
        if (Pos.Has) {
            // ⚠️07-30 유성 신고 "옮긴 뒤 알트탭하면 이전 자리로 돌아간다": 구판은 창이 조금이라도
            //   작업 영역을 벗어나면(작업표시줄 위에 살짝 걸치기만 해도) 저장을 **버리고** 자동 배치로 돌아갔다.
            //   → **화면 밖으로 완전히 나갔을 때만** 버린다. 살짝 걸친 건 그대로 존중한다.
            Rectangle b0 = Screen.PrimaryScreen.Bounds;
            bool gone = (Pos.X + Width < b0.Left + 24) || (Pos.X > b0.Right - 24)
                     || (Pos.Y + Height < b0.Top + 24) || (Pos.Y > b0.Bottom - 24);
            if (!gone) {
                at = new Point(Pos.X + PhysSize(baseW > 0 ? baseW : pillW, Cfg.PILL_H).Width <= b0.Right ? Math.Min(Pos.X, b0.Right - Width) : Pos.X, Pos.Y);   // 오른쪽으로 길어지다 화면 밖으로 나가면 그만큼만 안으로(줄면 제자리)
                return true;
            }
            Pos.Clear(); placed = false;   // 셈한 자리가 전과 같아도 지금은 거기 없다
        }
        var abd = new Native.APPBARDATA();
        abd.cbSize = Marshal.SizeOf(typeof(Native.APPBARDATA));
        Screen scr = Screen.PrimaryScreen;
        bool okBar = Native.SHAppBarMessage(Native.ABM_GETTASKBARPOS, ref abd) != IntPtr.Zero;
        // ⚠️알트탭·F11(전체화면)에서 트레이 폭·작업표시줄 상태가 잠깐 달라져 **알약이 왔다갔다했다**(유성 신고 07-30).
        //   1초마다 계산해서 옮기는 게 원인 → **계산 결과가 실제로 달라졌을 때만** 움직인다.
        //   읽기에 실패하면 아무것도 하지 않는다(폴백으로 튀느니 그 자리에 있는 게 낫다).
        if (!okBar) return false;

        // 트레이 아이콘 영역 왼쪽에 붙인다. **미문서 API라 실패를 전제**하고, 못 읽으면 그냥 가만히 둔다.
        int trayLeft = -1;
        Native.RECT tr;
        IntPtr tw = Native.FindWindowEx(Native.FindWindow("Shell_TrayWnd", null), IntPtr.Zero, "TrayNotifyWnd", null);
        if (tw != IntPtr.Zero && Native.GetWindowRect(tw, out tr) && tr.right > tr.left) trayLeft = tr.left;
        if (trayLeft <= 0 && placed) return false;   // 한 번 자리를 잡은 뒤엔 못 읽었다고 튀지 않는다

        int x, y, home = baseW > 0 ? PhysSize(baseW, Cfg.PILL_H).Width : Width;   // 길어지는 만큼은 오른쪽(알림 영역 위)으로
        if (okBar && abd.uEdge == Native.ABE_BOTTOM) {
            y = abd.rc.top - Height - Cfg.GAP;
            x = (trayLeft > 0 ? trayLeft : abd.rc.right - 260) - home - Cfg.GAP;
        } else if (okBar && abd.uEdge == Native.ABE_TOP) {
            y = abd.rc.bottom + Cfg.GAP;
            x = (trayLeft > 0 ? trayLeft : abd.rc.right - 260) - home - Cfg.GAP;
        } else {                                   // 작업표시줄이 좌·우에 있거나 못 읽었을 때
            y = scr.WorkingArea.Bottom - Height - Cfg.GAP;
            x = scr.WorkingArea.Right - Width - Cfg.GAP;
        }
        if (Cfg.Test) x -= (int)Math.Round(460 * Dpi());   // 시험판은 진짜 알약 왼쪽에(둘이 겹치지 않게)
        // 화면 밖으로 나가면 조용히 틀리지 말고 우하단으로 되돌린다
        if (x < scr.Bounds.Left || x + Width > scr.Bounds.Right) x = scr.WorkingArea.Right - Width - Cfg.GAP;
        if (y < scr.Bounds.Top || y + Height > scr.Bounds.Bottom) y = scr.WorkingArea.Bottom - Height - Cfg.GAP;
        // **계산 결과가 실제로 달라졌을 때만** 옮긴다. 매 초 같은 값을 다시 세팅하면 알트탭·F11 때
        //   순간적으로 다른 값이 나올 때마다 알약이 왔다갔다한다(유성 신고).
        if (placed && x == lastX && y == lastY) return false;
        lastX = x; lastY = y; placed = true;
        at = new Point(x, y);
        return true;
    }

    protected override void OnFormClosed(FormClosedEventArgs e) {
        if (tray != null) tray.Visible = false;
        base.OnFormClosed(e);
    }
}

// ══════════════════════════════════════════════════════════════
class AppWin : Form {
    WebView2 web;
    Pill pill;
    string pending;

    // 표시줄은 없애되 **크기 조절과 그림자는 살린다**(유성 07-30).
    //   `WS_THICKFRAME`을 style에 넣으면 제목 표시줄 없이도 ①가장자리를 잡아 크기 조절 ②DWM 그림자를 얻는다.
    //   유성 "그림자 되면 제일 베스트" — 초록 테두리 대신 이걸 쓴다.
    protected override CreateParams CreateParams {
        get {
            CreateParams cp = base.CreateParams;
            cp.Style |= 0x00C00000;   // WS_CAPTION — 그림자·스냅을 얻기 위해 '있는 척'만 한다(아래에서 안 그림)
            cp.Style |= 0x00040000;   // WS_THICKFRAME — 크기 조절 + 그림자
            cp.Style |= 0x00020000;   // WS_MINIMIZEBOX — 작업표시줄에서 최소화·복원
            return cp;
        }
    }
    // ③(08-01 유성 GO — 스파이크 실측 확정): 6px 색칠 띠를 **원천 제거**하고, 비클라이언트를
    //   **좌·우·아래만 프레임 두께로 남긴다**(Windows Terminal 방식). 그 밴드는 대부분(7/8px) 화면에
    //   안 보이는 영역이라 시각적으론 투명이고, DefWindowProc가 **7방향 리사이즈+네이티브 커서**를
    //   코드 0줄로 처리한다 — 페이지·주입이 죽어도 크기 조절은 산다. 위쪽은 0(캡션·흰 선 없음) —
    //   창 이동은 앱 페이지 상단 12px 그립이 `edge` 메시지로 맡는다(주입 아닌 페이지 내장 = 실패 지점 축소).
    //   그림자는 WS_CAPTION|WS_THICKFRAME이 남아 있어 DWM이 계속 그려 준다.
    const int WM_NCCALCSIZE = 0x0083;
    [StructLayout(LayoutKind.Sequential)]
    struct NCCALCSIZE_PARAMS { public Native.RECT rgrc0, rgrc1, rgrc2; public IntPtr lppos; }
    protected override void WndProc(ref Message m) {
        if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero) {
            var p = (NCCALCSIZE_PARAMS)Marshal.PtrToStructure(m.LParam, typeof(NCCALCSIZE_PARAMS));
            int pad = Native.GetSystemMetrics(Native.SM_CXPADDEDBORDER);
            int bx = Native.GetSystemMetrics(Native.SM_CXFRAME) + pad;
            int by = Native.GetSystemMetrics(Native.SM_CYFRAME) + pad;
            p.rgrc0.left += bx; p.rgrc0.right -= bx; p.rgrc0.bottom -= by;   // 위는 안 건드림
            Marshal.StructureToPtr(p, m.LParam, false);
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
        if (m.Msg == WM_WINDOWPOSCHANGED) KeepSize();
        // WM_NCHITTEST는 오버라이드하지 않는다 — 인셋으로 남긴 비클라이언트 밴드는 DefWindowProc가 판정한다.
    }

    // 9판(12-22 실측): 최소화 → 되돌리기마다 높이가 38px씩 자랐다(904 → 942 → 980 → 1018). WinForms가 되돌릴 때
    //   클라이언트 크기에 제목 표시줄 높이를 더해 다시 잡는데, 우리 창엔 그 줄이 없다(WS_CAPTION은 그림자용).
    //   ⇒ 최소화 직전 자리와 크기를 들고 있다가 되돌아온 그 자리에서 맞춘다.
    const int WM_WINDOWPOSCHANGED = 0x0047;
    Rectangle keep = Rectangle.Empty; bool wasMin = false;
    void KeepSize() {
        if (!IsHandleCreated) return;
        if (Native.IsIconic(Handle)) { wasMin = true; return; }
        if (WindowState != FormWindowState.Normal) return;   // 최대화는 그대로 둔다
        if (wasMin) {
            wasMin = false;   // 먼저 내린다 — 아래 Bounds가 이 함수를 다시 부른다
            if (!keep.IsEmpty && Bounds != keep && !GoneRect(keep)) Bounds = keep;   // 그사이 모니터가 빠졌으면 안 돌린다(여는 쪽이 FitToScreen)
        }
        keep = Bounds;
    }

    public AppWin(CoreWebView2Environment env, Pill p) {
        pill = p;
        Text = "생각공작소 근태" + (Cfg.Test ? " 시험판" : "");
        // 작업표시줄 버튼은 **남긴다** — 이게 없으면 Alt+Tab·최소화가 죽는다. 없애기로 한 건
        //   '고정된 런처 아이콘'(진입점 중복)이지 '열려 있는 창'이 아니다.
        ShowInTaskbar = true;
        // 유성 확정(07-30): **─ ▢ × 표시줄 자체를 없앤다. 그냥 네모 창만.**
        //   닫는 길 — ①앱 헤더 −(08-01 유성 지시 ② — 페이지가 close 메시지) ②알약 다시 누르기 ③트레이 메뉴.
        //   ESC도 걸어 두지만 WebView2가 포커스를 쥐면 폼 KeyDown이 안 와 사실상 예비용이다(정직).
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;   // CenterScreen은 1080 화면에서 창을 아래로 흘려보냈다(실측: 아래 470px 잘림)
        ClientSize = new Size(Cfg.APP_W, Cfg.APP_H);
        // ⚠️화면보다 큰 창은 아래쪽 버튼을 못 누르게 만든다. 작업표시줄을 뺀 실제 영역에 맞춰 줄이고 가운데 둔다.
        Load += delegate {
            PlaceOnOpen();   // 기억해 둔 자리·크기가 있으면 복원, 없거나 화면 밖이면 FitToScreen(유성 지시 ④). DWM(둥근 모서리·테두리 없음)도 안에서.
        };
        KeyPreview = true;
        KeyDown += delegate (object o, KeyEventArgs k) { if (k.KeyCode == Keys.Escape) FadeClose(); };   // 다른 닫는 길과 같은 페이드
        // 사용자가 창을 옮기거나 크기를 바꾼 결과만 저장한다 — ResizeEnd는 시스템 이동/크기 루프가 끝날 때만
        //   오고 프로그램이 옮긴 것(FitToScreen)엔 안 온다. 닫을 때 한 번 더 저장(마지막 상태 보존).
        ResizeEnd += delegate { SaveBounds(); };
        BackColor = Color.White;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

        // ③(08-01): 구판의 6px 색칠 띠(Padding)는 제거 — WebView2가 클라이언트를 꽉 채운다.
        //   크기 조절은 인셋으로 남긴 비클라이언트 밴드(위 WndProc)가, 이동은 페이지 상단 그립이 맡는다.
        //   BackColor·DefaultBackgroundColor는 `bg` 메시지로 페이지색을 따라간다(보이는 1px 경계·리사이즈 랙 흰 번쩍임 커버).
        web = new WebView2();
        web.Dock = DockStyle.Fill;
        web.DefaultBackgroundColor = Color.White;
        Controls.Add(web);
        web.CoreWebView2InitializationCompleted += OnReady;
        web.EnsureCoreWebView2Async(env);

        // ⚡**폴링을 걷어냈다(2026-07-31 — 유성 "앱 창 쓰는 동안 버벅임").**
        //   구판은 이 창에 `ExecuteScriptAsync`를 **잠금 150ms + 배경색 500ms = 초당 약 9회** 밀어넣었고,
        //   둘 다 겹침 방지가 없어 렌더러가 바쁘면 쌓였다. 그 렌더러가 곧 **앱의 애니메이션을 그리는 스레드**다.
        //   → 배경색은 페이지가 스스로 보고하고(EDGE_JS), 잠금은 이미 있던 이벤트 경로로 받는다.
        //     남은 폴링은 **1초 백스톱** 하나뿐이고 그마저 겹침 가드를 단다.
        lockPoll = new System.Windows.Forms.Timer();
        // ⚠️**전이**만 본다: 잠겨 있지 않던 창이 잠기는 순간(=퇴근 직후)에만 닫는다.
        //   "잠겨 있으면 닫는다"로 만들었더니 **이미 잠긴 앱을 열면 열리자마자 꺼졌다**(유성 신고 07-30).
        //   구판이 150ms까지 당긴 이유는 "PIN 화면이 번쩍인다"였는데, 진짜 원인은 주기가 아니라
        //   **즉시 경로(`close` 메시지)가 그냥 `Close()`로 연결돼 있던 것**이었다 → 그걸 FadeClose로 고쳐 폴링을 늦춘다.
        lockPoll.Interval = 1000;
        lockPoll.Tick += delegate {
            if (web == null || web.CoreWebView2 == null || closing || lockBusy) return;
            lockBusy = true;   // 앞선 조회가 안 끝났으면 새로 보내지 않는다(구판엔 이 가드가 없었다)
            try {
                web.CoreWebView2.ExecuteScriptAsync("localStorage.getItem('att_locked')")
                  .ContinueWith(delegate (System.Threading.Tasks.Task<string> t) {
                      if (IsDisposed) return;
                      string v = t.IsFaulted ? null : t.Result;
                      bool locked = (v != null && v.IndexOf('1') >= 0);
                      try {
                          BeginInvoke((MethodInvoker)delegate {
                              lockBusy = false;
                              if (closing || t.IsFaulted) return;
                              if (!locked) { sawUnlocked = true; }           // 열려서 쓰이는 중
                              else if (sawUnlocked) { FadeClose(); }         // 쓰던 창이 잠겼다 = 퇴근했다
                          });
                      } catch (Exception) { lockBusy = false; }
                  });
            } catch (Exception) { lockBusy = false; }
        };
        Shown += delegate { lockPoll.Start(); };
    }
    System.Windows.Forms.Timer lockPoll, fade;
    bool sawUnlocked = false, closing = false, lockBusy = false;
    public bool IsClosing { get { return closing; } }   // 페이드아웃 중 — OpenApp이 "닫힌 것"으로 치게 (Form.Closing 이벤트와 이름 충돌 회피)
    public string LastUrl = null;                     // 마지막으로 연 주소 — 같은 화면 재탐색(상태 소실) 방지

    // ── 유성 지시 ④: 창 위치·크기 기억 ──
    void SaveBounds() {
        if (closing || WindowState != FormWindowState.Normal) return;   // 최대화·페이드 중 값은 기억할 자리가 아니다
        AppPos.Save(Location.X, Location.Y, wide ? narrowW : Width, Height);   // 넓힌 동안엔 좁은 폭으로(다음에 열 땐 460 화면이 넓은 창에 뜨지 않게 — 7판)
    }
    // ── 7판(12-20): 상담일지 초안 메뉴에서만 창 넓힘 ──
    //   앱 페이지가 그 화면을 열면 {type:'wide'}, 다른 화면으로 가면 {type:'narrow'}. 왼쪽 끝은 그대로, 오른쪽으로만(대표 「나」 방향).
    //   넓힌 채 닫혀도 다음 창은 새 AppWin이라 PlaceOnOpen이 좁은 폭(SaveBounds가 저장한 값)으로 연다. 페이지는 그때 첫 화면.
    bool wide = false; int narrowW = 0;
    public bool IsWide { get { return wide; } }
    void SetWide(bool on) {
        if (on == wide || closing) return;
        if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
        float scale = 1f;
        try { using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f; } catch (Exception) { }
        Rectangle wa = Screen.FromControl(this).WorkingArea;
        int frame = Width - ClientSize.Width;
        if (on) {
            narrowW = Width;
            int want = (int)Math.Round(Cfg.WIDE_W * scale) + frame, min = (int)Math.Round(Cfg.WIDE_MIN * scale) + frame;
            int w = Math.Min(want, wa.Right - 8 - Left), x = Left;
            if (w < min) { w = Math.Min(want, wa.Width - 16); x = Math.Max(wa.Left + 8, wa.Right - 8 - w); }   // 오른쪽 공간이 모자라면 왼쪽으로 밂
            wide = true;
            Bounds = new Rectangle(x, Top, w, Height);
            EdgeLog("창 넓힘 " + narrowW + " → " + w + " (배율 " + scale + ")");
        } else {
            wide = false;
            int w = narrowW > 0 ? narrowW : (int)Math.Round(Cfg.APP_W * scale) + frame;
            Bounds = new Rectangle(Left, Top, w, Height);
            if (GoneRect(Bounds)) FitToScreen();
            EdgeLog("창 되돌림 → " + w);
        }
    }
    // 화면 밖 판정 — 어느 화면에도 "잡을 수 있는 만큼"(120×80) 걸쳐 있지 않으면 gone
    public static bool GoneRect(Rectangle r) {
        foreach (Screen s in Screen.AllScreens) {
            Rectangle ix = Rectangle.Intersect(s.WorkingArea, r);
            if (ix.Width >= 120 && ix.Height >= 80) return false;
        }
        return true;
    }
    public bool IsGone() { return GoneRect(Bounds); }
    public void PlaceOnOpen() {
        if (AppPos.Has) {
            float scale = 1f;
            try { using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f; } catch (Exception) { }
            int minW = (int)Math.Round(Cfg.APP_W * scale) + (Width - ClientSize.Width);
            // 12판(12-29 유성 「행정앱 기본 상태는 최소폭 이어야해」): 폭은 기억하지 않는다 — 자리와 높이만 그대로, 폭은 늘 최소폭.
            //   옛 판은 넓혀 둔 폭까지 되살려서, 한 번 넓힌 PC는 켤 때마다 폰 목업(안쪽 480px부터)으로 시작했다. 쓰는 동안 넓히는 것은 그대로 된다.
            Rectangle r = new Rectangle(AppPos.X, AppPos.Y, minW, AppPos.H);
            if (!GoneRect(r)) {   // 좁힌 폭으로 본다(넓은 창이 왼쪽 화면 밖에 걸쳐 있던 자리면 좁히면 안 보인다 → 가운데)
                MinimumSize = new Size(minW, 380);
                MaximumSize = Size.Empty;
                Bounds = r;
                // 화면이 줄었는데(해상도 변경) gone까지는 아닌 엣지 — 세로만 작업영역에 맞춘다(위치는 존중)
                Rectangle wa = Screen.FromRectangle(r).WorkingArea;
                if (Height > wa.Height) Height = wa.Height - 8;
                if (Bottom > wa.Bottom) Top = Math.Max(wa.Top, wa.Bottom - Height);
                ApplyDwm();
                return;
            }
        }
        FitToScreen();
        ApplyDwm();
    }
    void ApplyDwm() {
        // 테두리를 없앴으니 창이 배경에 붙어 보인다 → 윈도우가 그리는 둥근 모서리 + 그림자로 경계를 준다.
        int pref = Native.DWMWCP_ROUND;
        Native.DwmSetWindowAttribute(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, 4);
        // 유성 "초록 테두리는 별로. 투명으로. 그림자 되면 제일 베스트" → 테두리 없음(DWMWA_COLOR_NONE)
        int none = unchecked((int)0xFFFFFFFE);
        Native.DwmSetWindowAttribute(Handle, Native.DWMWA_BORDER_COLOR, ref none, 4);
    }
    // 유성 "퇴근 인터랙션 → 갑자기 키패드 → 갑자기 꺼짐"이 불편하다 →
    //   감지 즉시 화면을 숨겨 PIN 화면이 보이지 않게 하고, 창을 부드럽게 사라지게 한다.
    public void FadeClose() {   // 알약이 퇴근을 찍었을 때 Pill이 직접 부른다(그 문서의 잠금은 이 창이 못 본다)
        if (closing) return;
        closing = true;
        // 페이드가 시작된 순간부터 `AppOpen`은 false다(IsClosing) → 버튼 글자를 지금 '열기'로 되돌린다.
        //   안 하면 페이드 도는 ~0.4초 동안 '닫기'가 남아, 그걸 또 누르면 창이 다시 열린다(26차-11).
        if (pill != null) pill.PushAppState();
        if (lockPoll != null) lockPoll.Stop();
        try { web.Visible = false; } catch (Exception) { }   // 잠금 화면이 번쩍이지 않게 즉시 감춘다
        fade = new System.Windows.Forms.Timer();
        fade.Interval = 16;
        fade.Tick += delegate {
            Opacity -= 0.12;
            if (Opacity <= 0.02) { fade.Stop(); Close(); }
        };
        fade.Start();
    }
    // "rgb(242, 244, 246)" 같은 문자열(따옴표 포함)을 색으로. 실패하면 Empty를 돌려 손대지 않는다.
    static Color ParseRgb(string s) {
        try {
            int a = s.IndexOf('('), b = s.IndexOf(')');
            if (a < 0 || b < a) return Color.Empty;
            string[] p = s.Substring(a + 1, b - a - 1).Split(',');
            if (p.Length < 3) return Color.Empty;
            return Color.FromArgb(int.Parse(p[0].Trim()), int.Parse(p[1].Trim()), int.Parse(p[2].Trim()));
        } catch (Exception) { return Color.Empty; }
    }
    protected override void OnFormClosed(FormClosedEventArgs e) { if (lockPoll != null) lockPoll.Stop(); base.OnFormClosed(e); }

    void OnReady(object s, CoreWebView2InitializationCompletedEventArgs e) {
        if (!e.IsSuccess) { MessageBox.Show("앱을 띄우지 못했어요.\n" + e.InitializationException, Cfg.Title); return; }
        var c = web.CoreWebView2;
        c.Settings.AreDefaultContextMenusEnabled = false;
        c.Settings.AreDevToolsEnabled = false;
        c.Settings.IsStatusBarEnabled = false;
        c.WebMessageReceived += OnMessage;
        // ⚠️`AddScriptToExecuteOnDocumentCreatedAsync`는 **비동기 등록**이라 바로 뒤의 Navigate와 경합한다 →
        //   첫 문서에 안 실려 "가장자리에 올려도 커서가 안 바뀐다"가 됐다(유성 07-30 재신고).
        //   그래서 이동 완료 때마다 한 번 더 넣는다. 스크립트는 `__tfEdge` 가드로 두 번 걸려도 무해.
        try { c.AddScriptToExecuteOnDocumentCreatedAsync(EDGE_JS); EdgeLog("doc-created 등록"); }
        catch (Exception ex) { EdgeLog("doc-created 등록 실패: " + ex.Message); }
        c.NavigationCompleted += delegate {
            // ⚠️2026-07-31: 주입이 **한 번도 안 됐다**는 게 드러났다(`edge.log`가 아예 없었다 = edgeready 미수신).
            //   스크립트 자체는 헤드리스 Edge로 실제 페이지에 넣어 검증했고 예외 0·edgeready 발신까지 확인했다.
            //   그래서 이제 **부르는 쪽을 계측한다** — 실행 결과와 "정말 실렸나(`__tfEdge`)"를 따로 남긴다.
            //   결과를 안 보고 성공을 가정하지 않는다(이 파일에서 세 번 반복된 실수).
            try {
                c.ExecuteScriptAsync(EDGE_JS).ContinueWith(delegate (System.Threading.Tasks.Task<string> t) {
                    if (IsDisposed) return;
                    EdgeLog(t.IsFaulted ? ("주입 예외: " + t.Exception.GetBaseException().Message) : "주입 실행됨");
                    try {
                        BeginInvoke((MethodInvoker)delegate {
                            if (web == null || web.CoreWebView2 == null) return;
                            // 실렸는지 **직접 물어본다**. postMessage 가 막혀도 이건 답이 온다 → 두 실패를 구분한다.
                            // 후킹이 **정말** 걸렸는지 각각 확인한다(플래그만 보고 성공을 가정하지 않는다 — 그게 이 버그였다).
                            web.CoreWebView2.ExecuteScriptAsync("(function(){return 'tf='+String(!!window.__tfEdge)+' fetch='+String(String(window.fetch).indexOf('bump')>=0)+' setItem='+String(String(localStorage.setItem).indexOf('att_locked')>=0);})()")
                              .ContinueWith(delegate (System.Threading.Tasks.Task<string> t2) {
                                  EdgeLog(t2.IsFaulted ? ("확인 예외: " + t2.Exception.GetBaseException().Message)
                                                       : ("설치 확인 " + t2.Result));
                              });
                        });
                    } catch (Exception) { }
                });
            } catch (Exception ex) { EdgeLog("주입 호출 실패: " + ex.Message); }
        };
        // ⚠️ESC로 닫기는 넣지 않았다. `AcceleratorKeyPressed`는 `CoreWebView2Controller`에만 있고
        //   WinForms 래퍼가 그걸 노출하지 않는다(실측: 이벤트 목록에 없음). 억지로 뚫으면 **앱이 이미 쓰는
        //   ESC 동작(시트·모달 닫기)과 싸운다.** 닫는 길은 ①알약 다시 누르기 ②트레이 '근태 닫기' 둘로 간다.
        // 앱 안에서 외부 링크를 열면 기본 브라우저로 — 앱 창이 딴 페이지로 끌려가지 않게
        c.NewWindowRequested += delegate (object o, CoreWebView2NewWindowRequestedEventArgs a) {
            a.Handled = true;
            string to = a.Uri;
            // 12판(12-29 유성 「프로그램 창으로 행정앱처럼 열리는 걸 원했거든」): 스케줄표만 우리 창으로. 나머지는 전처럼 크롬.
            if (pill != null && SchedWin.Is(to)) { BeginInvoke((MethodInvoker)delegate { pill.OpenSched(to, this); }); return; }
            Outside.Open(to);
        };
        if (pending == null) LastUrl = Cfg.APP_URL;
        c.Navigate(Cfg.Bust(pending != null ? pending : Cfg.APP_URL));
        pending = null;
    }

    // 진단 로그 — 덮어쓰지 않고 **쌓는다**(한 줄짜리 덮어쓰기는 "언제 무엇이" 를 못 남긴다).
    //   토큰·PIN 같은 값은 절대 넣지 않는다(0-10). 타입 이름과 결과만.
    internal static void EdgeLog(string msg) {
        try {
            string f = Path.Combine(Cfg.DataDir(), "edge.log");
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + msg + Environment.NewLine;
            File.AppendAllText(f, line, Encoding.UTF8);
        } catch (Exception) { }
    }

    void OnMessage(object s, CoreWebView2WebMessageReceivedEventArgs e) {
        string j;
        try { j = e.TryGetWebMessageAsString(); } catch (Exception) { return; }
        if (j == null) return;
        string type = J.Str(j, "type");
        EdgeLog("메시지 수신: " + (type == null ? "(type 없음)" : type));
        if (type == "auth") { pill.OnAppAuth(J.Str(j, "token"), J.Str(j, "emp")); return; }
        if (type == "edgeready") { EdgeLog("edgeready 수신"); return; }   // 주입 성공 증거
        // 퇴근 뒤 앱이 잠기는 그 순간(주입한 setItem 후킹) — **여기가 즉시 경로**다.
        //   ⚠️구판은 맨 `Close()`라 잠금(PIN) 화면이 한 프레임 번쩍이고 창이 뚝 끊겼다. 그걸 메우려고
        //     잠금 폴링을 150ms까지 당겼던 것이다(=렉의 절반). FadeClose가 화면을 먼저 감추므로 폴링이 불필요해진다.
        if (type == "close") { BeginInvoke((MethodInvoker)delegate { FadeClose(); }); return; }
        if (type == "wide" || type == "narrow") { bool on = type == "wide"; BeginInvoke((MethodInvoker)delegate { SetWide(on); }); return; }   // 7판 — 상담일지 초안 화면에서만
        // 앱에서 도장·신청이 **서버까지 다녀온 뒤** 오는 신호 → 알약을 지금 갱신시킨다.
        //   `storage` 이벤트에만 기대지 않는 이유 = 컨트롤 두 개 사이 전파를 우리가 확인한 적 없다(호스트 경유는 검증된 길).
        if (type == "punched") { pill.WakePill(J.Str(j, "kind")); return; }
        // 페이지가 자기 배경색을 **바뀔 때만** 알려준다(구판은 호스트가 500ms마다 캐물었다).
        //   가장자리 6px 띠를 그 색으로 칠해 "테두리는 그림자만"(유성 확정)을 지킨다.
        if (type == "bg") {
            Color c = ParseRgb(J.Str(j, "color"));
            if (c != Color.Empty && BackColor != c) {   // WebMessageReceived는 UI 스레드다
                BackColor = c;
                try { web.DefaultBackgroundColor = c; } catch (Exception) { }   // 리사이즈 랙에 흰색이 비치지 않게(③)
            }
            return;
        }
        // ③(08-01): 창 **이동**만 페이지가 알린다(상단 12px 그립 — 앱 페이지 내장, attend/index.html).
        //   좌·우·아래 크기 조절은 비클라이언트 밴드를 DefWindowProc가 직접 처리하므로 메시지가 안 온다.
        if (type == "edge") {
            if (J.Str(j, "dir") == "t") { Native.ReleaseCapture(); Native.SendMessage(Handle, Native.WM_NCLBUTTONDOWN, Native.HTCAPTION, 0); }
            return;
        }
    }

    // 앱 페이지(index.html)를 건드리지 않고 가장자리 조작만 얹는다 — 레포의 앱 코드는 그대로.
    const string EDGE_JS =
      // ⚠️**성공 플래그는 맨 끝에서 세운다**(2026-07-31 실측으로 잡은 결함).
      //   구판은 첫 줄에서 `__tfEdge=1`을 세웠는데, 이 스크립트는 **문서 생성 시점**에도 한 번 돈다.
      //   그때는 `document.documentElement`가 **아직 null**이라 아래 `appendChild`에서 터지고 —
      //   **플래그만 남은 채** 나머지(가장자리 커서·setItem 후킹·fetch 후킹·배경색 보고)가 전부 안 실렸다.
      //   그리고 이동 완료 때의 **재주입은 그 플래그를 보고 매번 그냥 돌아갔다** = 영영 복구 불가.
      //   실측 증거: `tf=true`인데 `fetch후킹=false setItem후킹=false`.
      //   (07-30에 "가장자리 커서가 안 바뀐다"가 세 번 재신고된 것도 같은 뿌리 — 그때 넣은 재주입을 이 가드가 무력화했다.)
      //   → ①DOM이 없으면 **아무 흔적도 남기지 않고** 물러난다(다음 주입이 다시 시도할 수 있게)
      //     ②전부 성공한 **뒤에만** 플래그를 세운다.
      // ③(08-01): 가장자리 그립(커서·8방향 판정·edge 메시지)은 이 주입에서 **뺐다** —
      //   좌·우·아래 리사이즈=비클라이언트 밴드(DefWindowProc), 위 이동=앱 페이지 내장 그립(attend/index.html).
      //   주입에 남는 것은 도장 감지(fetch)·잠금 감춤(setItem)·배경색 보고(bg)뿐 = 실패해도 창 조작은 산다.
      "(function(){if(window.__tfEdge)return;" +
      "if(!document.documentElement||!document.body)return;" +
      "var P=function(o){if(window.chrome&&window.chrome.webview)window.chrome.webview.postMessage(JSON.stringify(o));};" +
      // 유성 "근태 앱에서 퇴근까지 누르면 앱이 꺼지게 해줘" — 앱은 퇴근 도장 뒤 스스로 잠근다(att_locked).
      //   그 순간을 가로채 창을 닫는다. 앱 레포 코드는 건드리지 않는다.
      // 🔑**여기가 PIN 화면이 안 보이게 하는 자리다**(2026-07-31 유성 "pin 입력 창이 안나왔으면 좋겠어").
      //   이 후킹은 앱이 `att_locked`를 쓰는 **그 순간 동기적으로** 실행된다 = 앱이 잠금 화면을 그리기 **전**이다.
      //   그래서 여기서 페이지를 바로 흐리게 시작하면, 뒤이어 그려지는 PIN 화면은 이미 투명해져 눈에 안 띈다.
      //   ⚠️호스트에 맡기면 늦는다 — postMessage→호스트→창 숨김은 왕복이라 그 사이에 렌더러가 PIN을 한 프레임 그린다
      //     (구판이 폴링을 150ms까지 당겼던 이유가 이거였고, 그래도 번쩍였다).
      //   유성 말대로 순서가 "부드럽게 사라지고 → 그 다음 잠금"이 된다. 잠금 자체는 그대로 걸린다(공용 PC라 생략 불가).
      "var _si=localStorage.setItem.bind(localStorage);" +
      "localStorage.setItem=function(k,v){_si(k,v);if(k==='att_locked'&&v){" +
      //   ⚠️여기서 **서서히** 흐리게 하면 안 된다 — 페이드는 불투명도 1에서 시작하므로 바로 다음 프레임(≈16ms)에
      //     PIN 화면이 90% 불투명도로 그려진다. 부드러움은 **창 페이드**가 이미 맡고 있고(유성 "부드럽게 사라지긴 하는데"),
      //     페이지는 그 전에 **즉시** 사라져 있어야 한다.
      "try{var r=document.documentElement;r.style.visibility='hidden';}catch(_e){}P({type:'close'});}};" +
      // ⚡앱에서 찍은 도장을 알약이 **즉시** 안다(2026-07-31 유성 신고 "앱은 로그인 상태인데 알약은 근무전").
      //   🔴**07-31 1차의 실패와 그 원인**: 요청을 *보내기 전에* 알렸다 → 알약이 **출근이 서버에 닿기 전에** 물어봤고,
      //     서버는 당연히 "열린 출근 없음"을 돌려줘 회색 그대로였다(그리고 다음 조회까지 60초). 낙관적 알림의 전형적 실패다.
      //     → **응답이 온 뒤에** 알린다. 그때는 서버에 이미 기록돼 있으므로 조회가 반드시 새 상태를 본다.
      //   🔴그리고 `storage` 이벤트 하나에만 기대지 않는다 — WebView2 컨트롤 두 개 사이의 전파는 우리가 **확인한 적 없는 사실**이다.
      //     호스트 경유(`punched` → Wake)는 이 앱의 다른 모든 것이 이미 쓰는 **검증된 길**이라 그쪽을 본선으로 둔다.
      //   ⚡`kind`도 같이 넘긴다(2026-07-31 유성 "출근 눌렀을 때 알약이 초록 되는 게 살짝 느리다").
      //     알약이 이걸 받으면 **서버에 다시 묻지 않고** 바로 초록으로 바꾼다 → 왕복 한 번(1.2~1.5초)이 사라진다.
      "var ACT=['punch','amend','extwork','request','cancel'];var _f=window.fetch;" +
      "window.fetch=function(){var hit=false,kind='';try{var o=arguments[1],b=o&&o.body;if(typeof b==='string'){" +
      "for(var i=0;i<ACT.length;i++){if(b.indexOf(ACT[i])>=0){hit=true;break;}}" +
      "if(hit){if(b.indexOf('\\\"kind\\\":\\\"in\\\"')>=0)kind='in';else if(b.indexOf('\\\"kind\\\":\\\"out\\\"')>=0)kind='out';}}" +
      "}catch(_e){}" +
      //   ⚠️`this`가 아니라 **window로 못 박아** 부른다 — 네이티브 fetch는 잘못된 수신자로 부르면 즉시 예외라
      //     여기서 헛디디면 앱의 **모든** 요청이 죽는다. 곁다리 기능 때문에 본체를 걸지 않는다.
      "var p=_f.apply(window,arguments);" +
      //   ⚠️알림 때문에 앱의 흐름을 바꾸지 않는다 — 원래 프라미스를 **그대로** 돌려주고(체인 교체 금지),
      //     성공·실패 양쪽에 곁가지로만 붙인다. 여기서 예외가 나도 앱은 영향받지 않는다.
      "if(hit&&p&&p.then){p.then(function(){bump(kind);},function(){bump(kind);});}" +
      "return p;};" +
      "function bump(k){try{localStorage.setItem('att_bump',String(Date.now()));}catch(_e){}P({type:'punched',kind:k||''});}" +
      // 가장자리 6px 띠 색 — **페이지가 스스로 보고한다**(구판은 호스트가 500ms마다 캐물어 렌더러를 방해했다).
      //   바뀔 때만 보내므로 실제 전송은 화면 전환 때 몇 번뿐이다.
      "function bg1(e){if(!e)return '';var v=getComputedStyle(e).backgroundColor;if(!v||v==='transparent')return '';" +
      "var p=v.split(',');if(p.length>3&&parseFloat(p[3])===0)return '';return v;}var lastBg='';" +
      "function bgTick(){try{var v=bg1(document.body)||bg1(document.documentElement)||bg1(document.getElementById('app'))||'';" +
      "if(v&&v!==lastBg){lastBg=v;P({type:'bg',color:v});}}catch(_e){}}setInterval(bgTick,1000);bgTick();" +
      // 여기까지 왔으면 전부 설치됐다 — **이제서야** 플래그를 세운다(중간에 터지면 다음 주입이 다시 한다).
      "window.__tfEdge=1;P({type:'edgeready'});" +
      "})();";

    public void Go(string url) {
        LastUrl = url;   // 비교는 base URL로(버스터가 붙으면 매번 다르니 여기 저장하는 건 원본)
        if (web.CoreWebView2 == null) { pending = url; return; }
        web.CoreWebView2.Navigate(Cfg.Bust(url));
    }

    // 작업표시줄을 뺀 실제 화면 안으로 밀어넣는다. 1080 화면에서 860 클라이언트+타이틀바가
    //   그냥은 안 들어가서 아래가 잘렸다(실측 07-30). 모니터가 바뀌어도 이 계산이 다시 돈다.
    public void FitToScreen() {
        // 최소화 상태로 열리는 경우가 실측됐다(07-30) — 위치·크기를 재기 전에 반드시 보통 상태로 되돌린다.
        //   최소화된 창은 GetWindowRect가 -32000을 돌려줘 아래 계산도 전부 무의미해진다.
        if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
        // ⚠️왼쪽에 미세한 회색 줄(유성 신고 07-30, 스크린샷 183942): 앱 본문이 `--maxw:460px`인데
        //   창이 그보다 조금 넓으면 남는 폭에 **몸통 배경(회색)이 비친다**. 배율이 100%가 아니면
        //   460 물리픽셀 ≠ 460 CSS픽셀이라 어긋난다 → **배율을 곱해 CSS 460px에 정확히 맞춘다.**
        float scale = 1f;
        try { using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f; } catch (Exception) { }
        int wantW = (int)Math.Round(Cfg.APP_W * scale);
        if (ClientSize.Width != wantW) ClientSize = new Size(wantW, ClientSize.Height);
        MinimumSize = new Size(wantW + (Width - ClientSize.Width), 380);
        MaximumSize = Size.Empty;   // 세로는 자유롭게(크기 조절을 열었으므로)
        Rectangle wa = Screen.FromControl(this).WorkingArea;
        int maxClientH = wa.Height - (Height - ClientSize.Height) - 16;
        if (maxClientH < 400) maxClientH = 400;
        // ⚠️구판 버그: 여기서 폭을 `Cfg.APP_W`(460 고정)로 되돌려 125/150% PC에서 위 DPI 보정(wantW)이 무효화됐다.
        if (ClientSize.Height > maxClientH) ClientSize = new Size(wantW, maxClientH);
        int x = wa.Left + Math.Max(0, (wa.Width - Width) / 2);
        int y = wa.Top + Math.Max(0, (wa.Height - Height) / 2);
        Location = new Point(x, y);
    }
}

// ══════════════════════════════════════════════════════════════
// 스케줄표 창(12판, 2026-12-29 — 유성 「크롬으로 열리는 게 아닌, 프로그램 창으로 행정앱처럼」)
//   앱 메뉴 「스케줄표」가 여는 둘째 창. 화면은 Pages의 attend/schedule/ 그대로이고, 여기는 창(자리, 닫기, 옮기기)만 맡는다.
//   13판(12-29 유성 「화면 최상단의 - ㅁ x 행을 없앨 수 있을까? 행정앱처럼.」): 윈도우 제목 줄이 없다. 화면 위쪽 줄(.bar)이 손잡이와 「−」(닫기)를 맡고 창에 알린다(여는쪽.js).
class SchedWin : Form {
    const int ASK_MS = 2000;   // 화면이 이만큼 답이 없으면 기다리지 않는다
    const int UP_MS = 12000;   // 닫은 뒤 이만큼까지 저장을 기다린다
    // 닫기 1 = 화면에 알린다: 화면은 beforeunload에서 적던 글을 이 컴퓨터에 담고, 아직 못 올린 글이 있으면 막는다. 창을 그냥 없애면 이 신호가 안 간다
    //   앞 = 칸에서 먼저 나가게 한다(고정 일정 칸은 나갈 때만 저장되고, 고치던 칸은 한글을 조합하던 채로 다시 그리면 화면이 계속 「적는 중」으로 안다) / 뒤 = 고치던 칸은 담으면서 저장된 것으로 끝난다. 창이 도로 남을 수 있으니 그 업무를 다시 그린다(안 그리면 고치기 칸이 껍데기로 남아, 거기 더 친 글이 사라졌다)
    const string LEAVE_JS = "(function(){var x=false;try{var a=document.activeElement;if(a&&a.closest('#big,#note'))a.blur();x=!!(ed||ce>0);}catch(_e){}var e=new Event('beforeunload',{cancelable:true});window.dispatchEvent(e);try{if(x&&sel)open(sel);}catch(_e){}return e.defaultPrevented?'left':'ok';})()";
    // 닫기 2 = 창을 숨긴 채 저장이 끝나길 기다린다. 앞의 저장이 도는 중에 닫으면 방금 친 글은 아직 떠나지도 않았다(그대로 없애면 이 컴퓨터에만 남아, 다시 열 때까지 다른 컴퓨터에서 안 보인다)
    //   stay = 못 올린다(인터넷 끊김, 열쇠 끝남, 저장 못 한 것)
    const string UP_JS = "(function(){try{if(SKA.busy)return 'wait';if(!SKA.pend&&!SKA.wait&&!skAll(skLive()).length)return 'done';if(skDead||stt==='off'||nf)return 'stay';if(!SKA.fails)skPush();return 'wait';}catch(_e){return 'done';}})()";
    // 닫기 3 = 「이 글은 내가 맡는다」는 표시를 놓는다(여는쪽.js). 창이 없어질 때 저절로 풀리는 것만 믿으면, 바로 다시 연 창이 그 글을 못 이어받을 때가 있었다(시험이 잡음)
    const string FREE_JS = "(function(){try{SKB.free();}catch(_e){}return 'ok';})()";
    // 살아 있나 = 여는 중이거나 저장할 수 있는 화면. boot = 여는 화면(ld가 떨어지면 못 연 것), skDead = 열쇠가 끝남. 죽었으면 바로 갈아 끼우므로 적던 글부터 담게 한다
    const string ALIVE_JS = "(function(){var b=document.getElementById('boot'),d;if(b)d=b.className!=='ld';else{try{d=!!skDead;}catch(_e){d=true;}}if(d){try{var a=document.activeElement;if(a&&a.closest('#big,#note'))a.blur();}catch(_e){}window.dispatchEvent(new Event('beforeunload',{cancelable:true}));}return d?'dead':'live';})()";
    WebView2 web;
    // ── 제목 줄 ── bare = 안 그린다. 화면이 「내 줄이 있다」(bar)고 알리지 않으면(못 떴거나, 줄이 없는 옛 화면이거나, 멈췄거나) 윈도우 줄을 돌려준다 — 안 그러면 옮길 데도 닫을 데도 없는 창이 된다
    const int BAR_MS = 3000;
    bool bare = true, bar = false;
    System.Windows.Forms.Timer barWait = new System.Windows.Forms.Timer();
    static string Bare(string url) { int h = url.IndexOf('#'); string u = h >= 0 ? url.Substring(0, h) : url; return u + (u.IndexOf('?') >= 0 ? "&" : "?") + "bare=1" + (h >= 0 ? url.Substring(h) : ""); }   // 화면에 「제목 줄이 없는 창」이라고 알림(12판까지는 안 붙음 = 화면이 「−」를 안 그린다)
    protected override void WndProc(ref Message m) {
        if (m.Msg == 0x0083 && bare && FormBorderStyle != FormBorderStyle.None && !Native.IsIconic(Handle)) {   // WM_NCCALCSIZE. 왼쪽, 오른쪽, 아래는 틀만큼 남겨 크기 조절은 윈도우가 한다(앱 창과 같은 방식)
            var r = (Native.RECT)Marshal.PtrToStructure(m.LParam, typeof(Native.RECT));   // wParam이 0이든 1이든 맨 앞이 창 자리다
            int pad = Native.MetricOf(Handle, Native.SM_CXPADDEDBORDER), bx = Native.MetricOf(Handle, Native.SM_CXFRAME) + pad, by = Native.MetricOf(Handle, Native.SM_CYFRAME) + pad;
            r.left += bx; r.right -= bx; r.bottom -= by;
            if (Native.IsZoomed(Handle) && Native.TaskbarHides()) r.bottom -= 2;   // 화면을 빈틈없이 채우면 숨은 작업 표시줄이 안 올라온다
            if (Native.IsZoomed(Handle)) r.top += by;   // 최대화한 창은 틀만큼 화면 밖으로 나가 있다 → 위도 들여야 줄이 안 잘린다
            Marshal.StructureToPtr(r, m.LParam, false);
            m.Result = IntPtr.Zero;
            return;
        }
        if (m.Msg == 0x0046 && away && bare) CutBack(m.LParam);   // WM_WINDOWPOSCHANGING
        base.WndProc(ref m);
        if (m.Msg == 0x0047) KeepSize();   // WM_WINDOWPOSCHANGED
    }
    // 내렸다 올리거나 최대화를 풀면 WinForms가 없는 제목 줄 높이를 더해 창이 31px씩 자란다(앱 창의 9판 고장과 같은 뿌리) → 꼭 그만큼 자라려는 신호에서 그만큼만 던다
    //   앞 자리로 통째로 되돌리지 않는다 — 최대화한 창을 끌어 내리거나 화면 반쪽에 붙인 자리를 망친다. 다 바뀐 뒤에 Height로 고치지도 않는다 — WinForms가 되돌리던 중이면 그 값을 잃고 가장 작은 크기로 줄어든다(시험이 잡음)
    Size keep = Size.Empty; bool away = false, backing = false;
    void KeepSize() {
        if (!IsHandleCreated || FormBorderStyle == FormBorderStyle.None) return;
        if (Native.IsIconic(Handle) || Native.IsZoomed(Handle)) { away = true; return; }
        if (!away) { keep = Size; return; }
        if (backing) return;
        backing = true;
        BeginInvoke((MethodInvoker)delegate {   // WinForms가 다 만진 다음
            backing = false;
            if (IsDisposed || Native.IsIconic(Handle) || Native.IsZoomed(Handle)) return;   // 그사이 또 내렸다
            away = false;
            keep = Size;
        });
    }
    void CutBack(IntPtr wp) {   // WINDOWPOS = 창 둘, x, y, cx, cy, flags
        int at = IntPtr.Size * 2, cx = Marshal.ReadInt32(wp, at + 8), cy = Marshal.ReadInt32(wp, at + 12);
        int extra = SystemInformation.CaptionHeight + Native.GetSystemMetrics(Native.SM_CYFRAME) + Native.GetSystemMetrics(Native.SM_CXPADDEDBORDER);
        if ((Marshal.ReadInt32(wp, at + 16) & Native.SWP_NOSIZE) == 0 && cx == keep.Width && cy == keep.Height + extra) Marshal.WriteInt32(wp, at + 12, keep.Height);
    }
    void SetBare(bool on) {
        if (bare == on || IsDisposed || !IsHandleCreated) return;
        bare = on;
        AppWin.EdgeLog("스케줄표 창: 윈도우 제목 줄 " + (on ? "없앰" : "돌려줌"));
        Native.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0037);   // 자리, 크기, 순서는 그대로, 틀만 다시 셈
    }
    void WaitBar() { bar = false; barWait.Stop(); barWait.Start(); }
    void OnBar(string j) {
        string type = J.Str(j, "type");
        if (type == "bar") { bar = true; barWait.Stop(); SetBare(true); }
        else if (type == "close") Close();   // 적던 글을 담고 저장을 기다리는 길 그대로
        else if (type == "side") {   // 16판: 행정 채팅을 펴면 그만큼 창을 오른쪽으로(스케줄표 크기는 그대로)
            int px; wantSide = J.Str(j, "on") == "1";
            if (int.TryParse(J.Str(j, "px"), out px) && px > 0 && px < 2000) sidePx = px;
            SideFit();
        }
        else if (FormBorderStyle == FormBorderStyle.None) return;   // 전체 화면에서는 안 옮긴다
        else if (type == "max") WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
        else if (type == "edge" && (Control.MouseButtons & MouseButtons.Left) != MouseButtons.None) {   // 그사이 뗐으면 안 옮긴다(창이 커서에 붙어 다닌다)
            Point p = Cursor.Position, c = PointToClient(p);
            int x, y;
            if (WindowState == FormWindowState.Normal && int.TryParse(J.Str(j, "x"), out x) && int.TryParse(J.Str(j, "y"), out y)) Location = new Point(Left + c.X - x, Top + c.Y - y);   // 신호가 오는 사이 손이 간 만큼 먼저 따라붙는다(누른 자리가 커서 밑에 그대로)
            Native.ReleaseCapture();
            Native.SendMessage(Handle, Native.WM_NCLBUTTONDOWN, Native.HTCAPTION, (p.Y << 16) | (p.X & 0xFFFF));
        }
    }
    // ── 옆 칸(행정 채팅) ── 최대화나 전체 화면이면 안 늘리고 「못 함」으로 답한다(화면이 안에서 편다). 되돌리면 그때 늘린다. 기억하는 자리에는 늘린 만큼을 뺀다
    bool wantSide = false; int sidePx = 0, side = 0, sideShift = 0; bool sideOn = false, sizing = false;
    void SideFit() {
        if (IsDisposed || WindowState == FormWindowState.Minimized) return;
        bool normal = WindowState == FormWindowState.Normal && !full, grew = false;
        sizing = true;
        try {
            if (normal && wantSide && side == 0 && sidePx > 0) {
                Rectangle wa = Screen.FromControl(this).WorkingArea;
                int edge = Native.MetricOf(Handle, Native.SM_CXFRAME) + Native.MetricOf(Handle, Native.SM_CXPADDEDBORDER);   // 눈에 안 보이는 창 틀
                if (Width - 2 * edge + sidePx <= wa.Width) {   // 오른쪽이 모자라면 모자란 만큼만 왼쪽으로
                    int x = Math.Max(wa.Left - edge, Math.Min(Left, wa.Right + edge - Width - sidePx));
                    sideShift = Left - x; side = sidePx; grew = true;
                    Bounds = new Rectangle(x, Top, Width + side, Height);
                }
            } else if (normal && !wantSide && side > 0) {
                int w = Math.Max(MinimumSize.Width, Width - side), x = Left + sideShift;
                side = sideShift = 0; grew = true;
                Bounds = new Rectangle(x, Top, w, Height);
            }
        } finally { sizing = false; }
        sideOn = normal && wantSide && side > 0;
        try { web.CoreWebView2.PostWebMessageAsString("{\"type\":\"side\",\"on\":" + (sideOn ? "true" : "false") + ",\"grew\":" + (grew ? "true" : "false") + "}"); } catch (Exception) { }
    }
    void SideLook() {   // 최대화, 전체 화면, 되돌리기 뒤
        if (sizing || !wantSide && side == 0 || !IsHandleCreated || WindowState == FormWindowState.Minimized) return;
        bool normal = WindowState == FormWindowState.Normal && !full;
        if (normal ? wantSide != (side > 0) || sideOn != wantSide : sideOn) BeginInvoke((MethodInvoker)SideFit);
    }
    bool came = false;   // 화면이 오기 시작했나(그 전에는 물을 데가 없다 — 물으면 올 때까지 답이 없다)
    bool loaded = false, sure = false, asking = false, max = false;
    DateTime crashed = DateTime.MinValue;
    MethodInvoker after;   // 닫힌 뒤 할 일(트레이 「끝내기」)
    bool hiding = false; int turn = 0; DateTime upTo;   // 숨긴 채 저장을 기다리는 중

    static string Home() { return new Uri(new Uri(Cfg.APP_URL), "schedule/").GetLeftPart(UriPartial.Path); }
    public static bool Is(string uri) {   // 정확히 우리 스케줄표 주소일 때만(? 와 # 뒤는 안 본다)
        Uri u;
        return Uri.TryCreate(uri, UriKind.Absolute, out u) && u.UserInfo == "" && u.GetLeftPart(UriPartial.Path) == Home();
    }

    public SchedWin(CoreWebView2Environment env, string url, Screen near) {
        Text = "스케줄표" + (Cfg.Test ? " 시험판" : "");
        BackColor = Color.White;
        StartPosition = FormStartPosition.Manual;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
        float zoom = 1f; try { using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) zoom = g.DpiX / 96f; } catch (Exception) { }
        MinimumSize = new Size((int)(480 * zoom), (int)(400 * zoom));   // 화면을 키워 쓰는 PC에서도 위쪽 줄에 잡을 데가 남게
        Rectangle r; bool m;
        if (SchedPos.Load(out r, out m)) {   // 화면 밖이면 아래에서 가까운 화면 안으로 당긴다
            Rectangle wa = Screen.FromRectangle(r).WorkingArea;
            r.Height = Math.Min(r.Height, wa.Height + 16);
            bool x = false;   // 닫기 버튼 자리가 어느 화면에든 있나(두 화면에 걸친 창은 그대로 둔다)
            foreach (Screen s in Screen.AllScreens) if (s.WorkingArea.Contains(r.Right - 40, Math.Max(r.Top + 16, wa.Top))) x = true;
            if (!x) { r.Width = Math.Min(r.Width, wa.Width); r.X = Math.Max(wa.Left, wa.Right - r.Width); }
            if (r.Top < wa.Top || r.Top > wa.Bottom - 80) r.Y = wa.Top;   // 제목 줄은 늘 잡을 수 있게
        } else {   // 처음 = 앱이 있는 화면의 9할
            Rectangle wa = near.WorkingArea;
            r = new Rectangle(wa.Left + wa.Width / 20, wa.Top + wa.Height / 20, wa.Width * 9 / 10, wa.Height * 9 / 10);
        }
        Bounds = r; keep = r.Size;
        if (m) { max = true; WindowState = FormWindowState.Maximized; }
        ResizeEnd += delegate { sideShift = 0; SavePos(); };   // 손으로 옮겼으면 채팅을 접어도 그 자리에
        barWait.Interval = BAR_MS;
        barWait.Tick += delegate { barWait.Stop(); if (!bar) SetBare(false); };
        FormClosed += delegate { barWait.Dispose(); };
        WaitBar();

        web = new WebView2();
        web.Dock = DockStyle.Fill;
        web.DefaultBackgroundColor = Color.White;
        Controls.Add(web);
        web.CoreWebView2InitializationCompleted += delegate (object s, CoreWebView2InitializationCompletedEventArgs e) {
            if (!e.IsSuccess) {   // 우리 창을 못 만들면 전처럼 크롬으로
                AppWin.EdgeLog("스케줄표 창 준비 실패: " + e.InitializationException.Message);
                BeginInvoke((MethodInvoker)delegate { CloseNow(); Outside.Open(url); });
                return;
            }
            var c = web.CoreWebView2;
            c.Settings.AreDevToolsEnabled = false;
            c.Settings.IsStatusBarEnabled = false;   // 링크에 올리면 아래에 주소가 뜨는 것
            c.NewWindowRequested += delegate (object o, CoreWebView2NewWindowRequestedEventArgs a) { a.Handled = true; Outside.Open(a.Uri); };
            c.NavigationStarting += delegate (object o, CoreWebView2NavigationStartingEventArgs a) {   // 이 창은 스케줄표만 — 링크나 떨어뜨린 파일이 표를 밀어내지 않게
                if (Is(a.Uri)) { WaitBar(); return; }
                a.Cancel = true;
                Outside.Open(a.Uri);
            };
            c.ProcessFailed += delegate (object o, CoreWebView2ProcessFailedEventArgs pe) {
                if (pe.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive) BeginInvoke((MethodInvoker)delegate { SetBare(false); });   // 멈춘 화면의 「−」는 안 눌린다
                if (pe.ProcessFailedKind != CoreWebView2ProcessFailedKind.RenderProcessExited) return;   // 통째로 죽은 것은 알약이 다시 켠다
                AppWin.EdgeLog("스케줄표 창: 화면이 죽음");
                bool again = (DateTime.Now - crashed).TotalSeconds < 30;   // 되살려도 또 죽으면 창을 닫는다(메뉴에서 새로 열면 된다)
                crashed = DateTime.Now;
                BeginInvoke((MethodInvoker)delegate { if (IsDisposed) return; if (again) CloseNow(); else { Back(); came = loaded = false; c.Reload(); } });
            };
            c.ContainsFullScreenElementChanged += delegate { SetFull(c.ContainsFullScreenElement); };   // 화면 오른쪽 위 「전체 화면」 버튼 — 크롬은 저절로 되지만 여기선 창이 직접 커져야 한다
            c.ContentLoading += delegate { came = true; };
            c.DOMContentLoaded += delegate { loaded = true; };   // NavigationCompleted만 보면 안 된다 — 글꼴까지 다 받아야 와서, 표가 다 떴는데도 「여는 중」으로 남는다(시험이 잡음)
            c.NavigationCompleted += delegate (object o, CoreWebView2NavigationCompletedEventArgs a) { loaded = true; if (!a.IsSuccess && !bar) SetBare(false); };
            c.WebMessageReceived += delegate (object o, CoreWebView2WebMessageReceivedEventArgs a) {
                string j;
                try { if (!Is(a.Source)) return; j = a.TryGetWebMessageAsString(); } catch (Exception) { return; }
                if (j != null) BeginInvoke((MethodInvoker)delegate { if (!IsDisposed) OnBar(j); });   // 받는 자리에서 바로 하면 옮기는 동안 화면의 답이 막힌다
            };
            c.Navigate(Cfg.Bust(Bare(url)));
        };
        web.EnsureCoreWebView2Async(env);
    }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        Native.TaskbarId(Handle, "ThinkFactory.Schedule");
        int round = Native.DWMWCP_ROUND, none = unchecked((int)0xFFFFFFFE);   // 앱 창과 같게: 둥근 모서리와 그림자, 테두리 선 없음
        Native.DwmSetWindowAttribute(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, 4);
        Native.DwmSetWindowAttribute(Handle, Native.DWMWA_BORDER_COLOR, ref none, 4);
        Native.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0037);
    }

    // 화면에 묻고 답을 받는다. 답이 없으면(멈춤) null
    void Ask(string js, Action<string> got) {
        bool done = false;
        var t = new System.Windows.Forms.Timer();
        Action<string> end = delegate (string v) { if (done) return; done = true; t.Stop(); t.Dispose(); if (v == null) AppWin.EdgeLog("스케줄표 창: 화면이 답이 없음"); got(v); };
        t.Interval = ASK_MS;
        t.Tick += delegate { end(null); };
        t.Start();
        try {
            web.CoreWebView2.ExecuteScriptAsync(js).ContinueWith(delegate (System.Threading.Tasks.Task<string> r) {
                string v = r.IsFaulted ? "" : r.Result;
                try { BeginInvoke((MethodInvoker)delegate { end(v); }); } catch (Exception) { }
            });
        } catch (Exception) { end(""); }
    }
    public void AskAlive(Action<bool> got) {
        if (!loaded) { got(true); return; }   // 아직 여는 중
        Ask(ALIVE_JS, delegate (string v) { got(v == null || v.IndexOf("live") >= 0); });
    }
    public void Front() {
        Back();   // 닫는 중에 다시 불렀다 = 닫지 않는다
        if (WindowState == FormWindowState.Minimized) WindowState = max && !full ? FormWindowState.Maximized : FormWindowState.Normal;
        if (AppWin.GoneRect(Bounds)) { WindowState = FormWindowState.Normal; Rectangle wa = Screen.PrimaryScreen.WorkingArea; Bounds = new Rectangle(wa.Left, wa.Top, Math.Min(Width, wa.Width), Math.Min(Height, wa.Height)); }
        Activate();
        BringToFront();
    }

    // ── 닫기 ──
    void Back() { if (hiding) { hiding = asking = false; after = null; Show(); } }   // 숨긴 창을 되돌린다(숨은 사이 화면이 죽었을 때도 — 되살아난 화면이 담아 둔 글을 이어서 올린다)
    public void CloseNow() { sure = true; Close(); }
    public void LeaveNow(MethodInvoker next) {   // 묻지도 올리길 기다리지도 않는다(열쇠가 이미 끝났다). 적던 글은 이 컴퓨터에 담긴다
        ++turn; after = null; hiding = asking = true; Hide();
        MethodInvoker end = delegate { if (!IsDisposed) CloseNow(); next(); };
        if (!came) { end(); return; }
        Ask(LEAVE_JS, delegate (string v) { if (IsDisposed) { next(); return; } Ask(FREE_JS, delegate (string v2) { end(); }); });
    }
    public void CloseThen(MethodInvoker next) { after = next; Close(); }
    protected override void OnFormClosing(FormClosingEventArgs e) {
        SavePos();
        // loaded로 거르지 않는다 — 바깥 글꼴을 받는 동안에는 표가 다 떠서 글을 치고 있어도 loaded가 아니다(시험이 가끔 틀려서 찾음)
        if (!sure && came) {
            if (e.CloseReason == CloseReason.WindowsShutDown) { try { web.CoreWebView2.ExecuteScriptAsync(LEAVE_JS); } catch (Exception) { } }   // 윈도우를 끄는 중이면 알리기만 하고 붙잡지 않는다
            else { e.Cancel = true; if (!asking) { asking = true; Ask(LEAVE_JS, OnLeave); } }
        }
        base.OnFormClosing(e);
    }
    void OnLeave(string v) {
        if (IsDisposed) return;
        bool ok = v != null && v.IndexOf("ok") >= 0, left = v != null && v.IndexOf("left") >= 0;
        if (!ok && !left && (loaded || v == null)) AskClose("화면이 멈춰서 답이 없어요.\n방금 적은 글은 남지 않을 수 있어요.\n\n창을 닫을까요?");
        else if (left) AskClose(LEFT);
        else if (ok) { hiding = true; upTo = DateTime.Now.AddMilliseconds(UP_MS); Hide(); WaitUp(++turn); }
        else CloseNow();
    }
    void WaitUp(int my) {
        Ask(UP_JS, delegate (string v) {
            if (IsDisposed || !hiding || my != turn) return;   // 그사이 다시 불렀다
            if (v != null && v.IndexOf("wait") >= 0 && DateTime.Now < upTo) {
                var t = new System.Windows.Forms.Timer(); t.Interval = 250;
                t.Tick += delegate { t.Stop(); t.Dispose(); if (!IsDisposed && hiding && my == turn) WaitUp(my); };
                t.Start();
            } else if (v != null && v.IndexOf("done") >= 0 || v == "null" && !loaded) LetGo();   // null = 화면이 바뀌는 중(여는 중에 닫음)
            else { hiding = false; Show(); AskClose(LEFT); }   // 다 올렸다는 답이 아니면 창을 되돌리고 묻는다
        });
    }
    const string LEFT = "아직 올리지 못한 글이 있어요.\n글은 이 컴퓨터에 남아 있고, 스케줄표를 다시 열면 이어서 올려요.\n\n창을 닫을까요?";
    void AskClose(string say) {
        if (WindowState == FormWindowState.Minimized) Front();
        if (Native.MessageBoxW(Handle, say, Text, 4) == 6) LetGo();   // 4 = 예/아니요, 6 = 예
        else { asking = false; after = null; }
    }
    void LetGo() { Ask(FREE_JS, delegate { if (!IsDisposed && asking) CloseNow(); }); }
    protected override void OnFormClosed(FormClosedEventArgs e) {
        AppWin.EdgeLog("스케줄표 창 닫힘");
        base.OnFormClosed(e);
        if (after != null) { MethodInvoker f = after; after = null; f(); }
    }

    // ── 전체 화면 ── 제목 줄과 작업 표시줄까지 덮고, 끝나면 앞의 자리로. 그동안의 크기는 기억하지 않는다
    bool full = false; Rectangle before;
    void SetFull(bool on) {
        if (on == full) return;
        if (on) {
            SavePos();
            bool m = max;
            before = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            full = true;
            Rectangle scr = Screen.FromControl(this).Bounds;
            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None;
            Bounds = scr;
            max = m;
            SideLook();
        } else {
            bool m = max;
            FormBorderStyle = FormBorderStyle.Sizable;
            Bounds = before;
            full = false;
            if (m) WindowState = FormWindowState.Maximized;
            SideLook();
        }
    }

    // ── 자리 ──
    protected override void OnResize(EventArgs e) { base.OnResize(e); if (!full && WindowState != FormWindowState.Minimized) max = WindowState == FormWindowState.Maximized; SideLook(); }
    void SavePos() {
        if (full) return;
        Rectangle r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        if (side > 0) { r.X += sideShift; r.Width = Math.Max(MinimumSize.Width, r.Width - side); }
        SchedPos.Save(r, max);
    }
}

// ══════════════════════════════════════════════════════════════
// 미리보기 창(4판 10-10 — 디자인 5차 M1 「알약 왼쪽 위에서 피어난다」, 원칙 §4.18)
//   새 문의가 오면 알약 왼쪽 위에 작은 카드(CSS 260×62)가 피어났다가 4.5초 뒤 사라진다. 누르면 앱이 앞으로(갈 곳은 알약 페이지가 정함).
//   ⚠️카드 그림은 exe 안(NavigateToString)에 둔다 — attend/widget/ 아래 파일로 두면 오프라인 때 sw가 그 주소에 **알약 페이지**를
//     대신 줘서(sw.js 폴백 규칙) 이 창에서 두 번째 알약이 돌며 GAS를 두드린다. 글(「홈페이지 문의」·첫 줄)은 알약 페이지가 notify로 보낸다.
//   ⚠️투명 창이 아니라(WebView2는 알파 0/255만) **창 크기를 키워** 피어남을 흉내 낸다: WebView2는 처음부터 제 크기로 두고
//     폼만 0.15배 → 1배(5차 곡선, 살짝 넘침)로 키워 잘라 보인다 = 매 프레임 WebView2 크기를 안 바꾼다(매끄러움은 실기기 눈 확인 대상).
//   모서리·테두리·그림자는 알약처럼 윈도우가 그린다(DWM — 반지름이 5차의 14px보다 작다, 계획 프리뷰 「실제 창과 다른 점」).
class PeekWin : Form {
    WebView2 web;
    Pill pill;
    bool pageReady = false, showing = false, growing = false, queued = false;
    string qTitle = "", qText = ""; bool qGreen = false;
    Rectangle full;
    bool above = true;
    System.Windows.Forms.Timer anim, life;
    Stopwatch sw = new Stopwatch();

    protected override CreateParams CreateParams {
        get {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x08000000;  // WS_EX_NOACTIVATE — 쓰던 창의 포커스를 안 뺏는다(현아쌤이 타자 치던 중이어도)
            cp.ExStyle |= 0x00000080;  // WS_EX_TOOLWINDOW — 작업 표시줄·Alt+Tab에 안 뜬다
            cp.ExStyle |= 0x00000008;  // WS_EX_TOPMOST
            return cp;
        }
    }
    protected override bool ShowWithoutActivation { get { return true; } }

    public PeekWin(CoreWebView2Environment env, Pill p) {
        pill = p;
        Text = "생각공작소 미리보기";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.White;
        Bounds = new Rectangle(-32000, -32000, 1, 1);
        web = new WebView2();
        web.DefaultBackgroundColor = Color.White;
        web.Location = Point.Empty;
        web.Size = new Size(Alert.PEEK_W, Alert.PEEK_H);
        Controls.Add(web);
        web.CoreWebView2InitializationCompleted += OnReady;
        web.EnsureCoreWebView2Async(env);
        anim = new System.Windows.Forms.Timer(); anim.Interval = 15; anim.Tick += delegate { Step(); };
        life = new System.Windows.Forms.Timer(); life.Interval = 4500; life.Tick += delegate { life.Stop(); BeginHide(); };
    }
    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        int pref = Native.DWMWCP_ROUND;
        Native.DwmSetWindowAttribute(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, 4);
        int bgr = 0xEBE8E5;   // 테두리 g200 #e5e8eb (COLORREF = 0x00BBGGRR)
        Native.DwmSetWindowAttribute(Handle, Native.DWMWA_BORDER_COLOR, ref bgr, 4);
    }
    // 미리 데우기 — 화면 밖에 1×1로 한 번 띄워 WebView2를 준비시키고, 페이지가 ready를 보내면 숨긴다(숨긴 폼은 WebView2가 안 깨어난다)
    public void Warm() { if (!Visible && !showing) { Bounds = new Rectangle(-32000, -32000, 1, 1); Show(); } }

    void OnReady(object s, CoreWebView2InitializationCompletedEventArgs e) {
        if (!e.IsSuccess) { AppWin.EdgeLog("미리보기 창 준비 실패: " + e.InitializationException.Message); return; }
        var c = web.CoreWebView2;
        c.Settings.AreDefaultContextMenusEnabled = false;
        c.Settings.AreDevToolsEnabled = false;
        c.Settings.IsStatusBarEnabled = false;
        c.Settings.IsZoomControlEnabled = false;
        c.WebMessageReceived += OnMessage;
        // 이 창의 WebView2가 죽으면 창째 닫는다 — 알약이 다음 문의 때 새로 만든다(살리려다 반쯤 산 창이 남는 것보다 단순하다)
        c.ProcessFailed += delegate (object o, CoreWebView2ProcessFailedEventArgs pe) {
            AppWin.EdgeLog("미리보기 창 WebView2 죽음: " + pe.ProcessFailedKind + " — 다음 문의 때 새로 만듦");
            try { BeginInvoke((MethodInvoker)delegate { anim.Stop(); life.Stop(); Close(); }); } catch (Exception) { }
        };
        c.NavigateToString(PEEK_HTML);
    }
    void OnMessage(object s, CoreWebView2WebMessageReceivedEventArgs e) {
        string j;
        try { j = e.TryGetWebMessageAsString(); } catch (Exception) { return; }
        string type = J.Str(j ?? "", "type");
        if (type == "ready") {
            pageReady = true;
            AppWin.EdgeLog("미리보기 준비됨");
            if (queued) { queued = false; Pop(full, above, qTitle, qText, qGreen); }
            else if (!showing) Hide();
            return;
        }
        if (type == "click") { HideNow(); pill.OnPeekClick(); return; }
    }

    // 띄운다. 이미 떠 있으면 글만 바꾸고 4.5초를 다시 센다(다시 피어나지 않음 — 5차 peek()와 같은 결)
    public void Pop(Rectangle r, bool up, string title, string text, bool green) {
        full = r; above = up;
        web.Size = r.Size;
        if (!pageReady) {   // 아직 준비 중(데우기 전 첫 문의) — 받아 두었다가 ready 때 띄운다
            queued = true; qTitle = title; qText = text; qGreen = green;
            if (!Visible) { Bounds = new Rectangle(-32000, -32000, 1, 1); Show(); }
            return;
        }
        bool shrinking = anim.Enabled && !growing;
        Post("{\"type\":\"show\",\"title\":" + J.Q(title) + ",\"text\":" + J.Q(text) + ",\"green\":" + (green ? "true" : "false") + ",\"again\":" + (showing && !shrinking ? "true" : "false") + "}");
        life.Stop(); life.Start();
        if (showing && !shrinking) return;
        showing = true; growing = true; sw.Reset(); sw.Start();
        Apply(.15);
        if (!Visible) Show();
        pill.Above(Handle);
        anim.Start();
        AppWin.EdgeLog("미리보기 뜸 " + full.X + "," + full.Y + " " + full.Width + "×" + full.Height + (above ? " 알약 위" : " 알약 아래"));   // 자리만(글은 안 씀)
    }
    // 배율 s(0.15~약 1.1)만큼의 창 — 알약 쪽 모서리를 붙잡고 자란다(위에 뜨면 아래 왼쪽 = 5차 transform-origin:left bottom)
    void Apply(double s) {
        int w = Math.Max(1, (int)Math.Round(full.Width * s)), h = Math.Max(1, (int)Math.Round(full.Height * s));
        SetBounds(full.Left, above ? full.Bottom - h : full.Top, w, h);
        web.Location = new Point(0, above ? h - full.Height : 0);
    }
    void Step() {
        double t = sw.ElapsedMilliseconds / (growing ? 500.0 : 300.0);
        if (t >= 1) {
            anim.Stop();
            if (growing) Apply(1); else HideNow();
            return;
        }
        double p = growing ? Alert.Bezier(.3, 1.35, .5, 1, t) : 1 - Alert.Bezier(.25, .1, .25, 1, t);
        Apply(.15 + .85 * p);
    }
    void BeginHide() {
        if (!showing) return;
        Post("{\"type\":\"hide\"}");   // 글은 먼저 흐려지고(0.25초) 창은 0.3초에 걸쳐 줄어든다(5차 .peek 퇴장 값)
        growing = false; sw.Reset(); sw.Start(); anim.Start();
    }
    public void Cancel() { queued = false; if (showing) HideNow(); }   // 17판: 전화 카드가 뜬다
    void HideNow() {
        anim.Stop(); life.Stop(); showing = false; growing = false;
        Post("{\"type\":\"hide\"}");
        Hide();
    }
    void Post(string json) { try { if (web.CoreWebView2 != null) web.CoreWebView2.PostWebMessageAsString(json); } catch (Exception) { } }

    // 카드 = 5차 .peek 실값(.s 12px g600 + 빨간 점 7px / .m 14px 600 g900 한 줄 말줄임). 폰트·색은 알약 페이지와 같은 Pretendard·토큰.
    const string PEEK_HTML =
      "<!doctype html><html lang=\"ko\"><head><meta charset=\"utf-8\">" +
      "<link rel=\"stylesheet\" href=\"https://cdn.jsdelivr.net/gh/orioncactus/pretendard@v1.3.9/dist/web/variable/pretendardvariable.min.css\">" +
      "<style>html,body{margin:0;height:100%;background:#fff;overflow:hidden}" +
      "body{font-family:'Pretendard Variable',Pretendard,'Malgun Gothic',sans-serif;word-break:keep-all;padding:11px 13px;box-sizing:border-box;cursor:pointer;-webkit-user-select:none;user-select:none}" +
      "#c{opacity:0;transition:opacity .25s}#c.on{opacity:1;transition-delay:.18s}" +
      ".s{font-size:12px;line-height:18px;color:#6b7684;display:flex;align-items:center;gap:6px}" +
      ".s i{width:7px;height:7px;border-radius:50%;background:#f04452;flex:none}.s i.g{background:#3a8a5f}" +
      ".m{font-size:14px;font-weight:600;line-height:20px;color:#191f28;margin-top:2px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}" +
      "</style></head><body><div id=\"c\"><div class=\"s\"><i id=\"d\"></i><span id=\"t\"></span></div><div class=\"m\" id=\"x\"></div></div><script>" +
      "var P=function(o){window.chrome.webview.postMessage(JSON.stringify(o));},c=document.getElementById('c');" +
      "window.chrome.webview.addEventListener('message',function(e){var d;try{d=JSON.parse(e.data);}catch(_e){return;}" +
      "if(d.type==='show'){document.getElementById('t').textContent=d.title||'';document.getElementById('x').textContent=d.text||'';document.getElementById('d').className=d.green?'g':'';" +
      "if(!d.again){c.classList.remove('on');void c.offsetWidth;c.classList.add('on');}}" +
      "else if(d.type==='hide'){c.classList.remove('on');}});" +
      "document.addEventListener('click',function(){P({type:'click'});});P({type:'ready'});" +
      "</script></body></html>";
}

// ══════════════════════════════════════════════════════════════
// 전화 카드 창(17판, 2027-01-02) — 센터에 전화가 오면 알약 위에 뜬다. 화면 = attend call/(모양, 글, 언제 뜨고 닫히나, 메모, 보내기 전부 거기)
//   · 화면은 늘 324 × 560 그대로 두고 창만 그 바닥에 붙여 잘라 보인다(늘어날 때 위로만 자라고, 매 프레임 화면 크기를 안 바꾼다 — 미리보기 창과 같은 길)
//   · 포커스를 안 뺏는다(WS_EX_NOACTIVATE). 사람이 적는 칸을 눌러 화면이 keys를 보낼 때만 키보드를 받고, keys-back이면 쓰던 창으로 돌려준다
//   · 이름, 번호, 메모는 이 창을 지나지 않는다(화면끼리 직접) → PC 로그에도 안 남는다
// 창 움직임 — 모니터 갱신(vsync)마다 한 걸음, 자리는 걸음 수가 아니라 지난 시간으로 정한다
//   WinForms 타이머는 할 일이 밀리면 맨 나중에 불려 움직임이 멈칫한다(2027-01-02 잼 — 걸음 사이 최대 0.3초)
class Glide {
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    readonly Control c; volatile int run = 0;
    public bool On = false;
    public Glide(Control owner) { c = owner; }
    public void Start(int ms, Action<double> step, MethodInvoker end, int wait = 0) {   // wait = 화면이 새 크기로 그릴 틈(ms) — 그 전에 움직이면 끝에 흰 틈이 보인다
        int me = ++run; On = true; var waiting = new int[1];   // 움직임마다 따로 — 같이 쓰면 앞 움직임이 남긴 표시가 다음 움직임을 영영 막는다
        step(0);
        var sw = Stopwatch.StartNew(); long at = -wait, seen = 0;
        var th = new System.Threading.Thread(delegate () {
            while (me == run && sw.ElapsedMilliseconds < ms + wait + 4000) {
                if (DwmFlush() != 0) System.Threading.Thread.Sleep(15);
                if (System.Threading.Interlocked.CompareExchange(ref waiting[0], 1, 0) != 0) continue;   // 앞 걸음을 아직 못 그렸으면 건너뛴다(밀리지 않게)
                try {
                    c.BeginInvoke((MethodInvoker)delegate {
                        if (me != run) return;
                        waiting[0] = 0;
                        long now = sw.ElapsedMilliseconds; at += Math.Min(STEP_MAX, now - seen); seen = now;   // 바빠서 한참 못 그렸으면 그만큼 건너뛰지 않고 이어서(뚝 튀지 않게)
                        double p = at <= 0 ? 0 : Math.Min(1, at / (double)ms);
                        step(p);
                        if (p >= 1 && me == run) { Stop(); if (end != null) end(); }
                    });
                } catch (Exception) { return; }   // 창이 닫혔다
            }
            // 화면이 몇 초 멈춰(절전 복귀, 심한 렉) 시간이 다 됐으면 끝 모양으로 마무리한다 — 안 하면 중간 크기로 남는다
            if (me == run) try { c.BeginInvoke((MethodInvoker)delegate { if (me != run) return; step(1); Stop(); if (end != null) end(); }); } catch (Exception) { }
        });
        th.IsBackground = true; th.Start();
    }
    public void Stop() { run++; On = false; }
    const int STEP_MAX = 34;
}

class CardWin : Form {
    public const int W = 324, MAX = 560;
    WebView2 web;
    Pill pill;
    int cssH = 200;
    bool want = false, warming = false;
    public bool Busy = false;
    public bool Up { get { return want && Visible; } }

    protected override CreateParams CreateParams {
        get {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x08000000;  // WS_EX_NOACTIVATE
            cp.ExStyle |= 0x00000080;  // WS_EX_TOOLWINDOW
            cp.ExStyle |= 0x00000008;  // WS_EX_TOPMOST
            cp.ExStyle |= 0x00200000;  // WS_EX_NOREDIRECTIONBITMAP — 창 바탕이 없다 = 화면의 투명한 자리로 뒤가 보인다
            return cp;
        }
    }
    protected override bool ShowWithoutActivation { get { return true; } }

    public CardWin(CoreWebView2Environment env, Pill p) {
        pill = p;
        Text = "생각공작소 통화 카드";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.White;
        Bounds = new Rectangle(-32000, -32000, 1, 1);
        web = new WebView2();
        web.DefaultBackgroundColor = Color.Transparent;
        web.Location = Point.Empty;
        web.Size = Px(W, MAX);
        Controls.Add(web);
        web.CoreWebView2InitializationCompleted += OnReady;
        web.EnsureCoreWebView2Async(env);
    }
    Size Px(int w, int h) { float s = pill.CardScale; return new Size((int)Math.Ceiling(w * s), (int)Math.Ceiling(h * s)); }
    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        int pref = 2;   // 둥글게 — 화면이 glide 를 실어 보내면(edge) 끄고 모서리와 그림자를 화면이 그린다
        Native.DwmSetWindowAttribute(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, 4);
        int bgr = 0xEBE8E5;   // 테두리 g200
        Native.DwmSetWindowAttribute(Handle, Native.DWMWA_BORDER_COLOR, ref bgr, 4);
    }
    // 화면 밖에 1×1로 한 번 띄워 WebView2를 깨우고, 화면이 ready를 보내면 숨긴다
    public void Warm() { warming = true; Bounds = new Rectangle(-32000, -32000, 1, 1); Show(); }

    void OnReady(object s, CoreWebView2InitializationCompletedEventArgs e) {
        if (!e.IsSuccess) { AppWin.EdgeLog("통화 카드 창 준비 실패: " + e.InitializationException.Message); return; }
        var c = web.CoreWebView2;
        c.Settings.AreDefaultContextMenusEnabled = false;
        c.Settings.AreDevToolsEnabled = false;
        c.Settings.IsStatusBarEnabled = false;
        c.Settings.IsZoomControlEnabled = false;
        c.WebMessageReceived += OnMessage;
        c.ProcessFailed += delegate (object o, CoreWebView2ProcessFailedEventArgs pe) {
            if (pe.ProcessFailedKind != CoreWebView2ProcessFailedKind.RenderProcessExited && pe.ProcessFailedKind != CoreWebView2ProcessFailedKind.BrowserProcessExited) return;   // 그림 처리 같은 곁 프로세스는 저절로 살아난다
            // 창째 닫는다 — 다음 전화 때 알약이 답이 없는 것을 알고 새로 만든다
            AppWin.EdgeLog("통화 카드 창 WebView2 죽음: " + pe.ProcessFailedKind);
            try { BeginInvoke((MethodInvoker)delegate { want = false; Busy = false; Close(); }); } catch (Exception) { }
        };
        c.Navigate(Cfg.Bust(Cfg.CARD_URL));
    }
    void OnMessage(object s, CoreWebView2WebMessageReceivedEventArgs e) {
        string j;
        try { j = e.TryGetWebMessageAsString(); } catch (Exception) { return; }
        string type = J.Str(j ?? "", "type");
        if (type == "card-h") { GrowTo(Clamp(J.Int(j, "h", cssH))); return; }
        if (type == "card-busy") { Busy = J.Bool(j, "on"); return; }
        AppWin.EdgeLog("통화 카드: " + type);
        if (type == "edge") { plate = J.Bool(j, "glide"); cut = Rectangle.Empty; if (want) { want = false; Hide(); }   /* 새로 읽힌 화면은 카드를 안 띄운 상태다 — 안 보이는 창이 누름만 막지 않게 */ int none = Native.DWM_NONE; Native.DwmSetWindowAttribute(Handle, Native.DWMWA_BORDER_COLOR, ref none, 4); int pref = plate ? 1 : 2; Native.DwmSetWindowAttribute(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, 4); try { web.CoreWebView2.PostWebMessageAsString("{\"type\":\"edge-ok\",\"glide\":true}"); } catch (Exception) { } return; }   // 18판: 화면이 가장자리를 그린다(알약과 같게)
        if (type == "ready") { if (warming && !want) { warming = false; Hide(); } return; }
        if (type == "card-show") { cssH = Clamp(J.Int(j, "h", cssH)); want = true; warming = false; pill.OnCardShow(); Follow(); if (pill.Visible) { if (!Visible) Show(); KeepTop(); } return; }
        if (type == "card-hide") { want = false; ReturnKeys(); if (!warming) Hide(); return; }
        if (type == "keys") { TakeKeys(); return; }
        if (type == "keys-back") { ReturnKeys(); return; }
    }
    public void FlushThen(MethodInvoker then) {
        try { if (web.CoreWebView2 != null) web.CoreWebView2.PostWebMessageAsString("{\"type\":\"flush\"}"); } catch (Exception) { }
        int n = 0; var t = new System.Windows.Forms.Timer(); t.Interval = 100;
        t.Tick += delegate { if (Busy && ++n < 40) return; t.Stop(); then(); };
        t.Start();
    }
    static int Clamp(int h) { return Math.Max(40, Math.Min(MAX, h)); }

    // 창은 크기가 안 바뀌는 투명한 판이다. 카드의 모양(둥근 모서리, 그림자, 가장자리)과 늘고 주는 움직임은 전부 화면이 그 안에서 그린다.
    //   창을 키우며 따라가면 한 걸음에 3 ~ 38ms가 걸려 글이 떨렸다(2027-01-02 잼). 눌리는 자리는 카드 둘레(그림자까지)만 = 창 모양(region)
    bool plate = false;   // 화면이 투명한 판에 그릴 줄 안다(edge 에 glide 를 실어 보냄). 옛 화면이면 판 여백 없이
    const int SIDE = 20, UNDER = 24;   // 그림자가 번질 자리(옆과 위, 아래) — call/index.html 의 body.glide #dock 과 같은 값
    void GrowTo(int h) {
        if (h == cssH) return;
        int old = cssH; cssH = h; if (!want) return;
        if (!plate) { Follow(); return; }   // 옛 화면 = 바탕이 불투명하다 → 여유 자리를 두면 그대로 보인다
        // 움직이는 동안은 자리를 넉넉히 두고(걸음마다 자르면 밀리고 윗변이 잘린다), 마지막 높이가 온 0.26초 뒤에 한 번만 맞춘다
        if (cutT == null) { cutT = new System.Windows.Forms.Timer(); cutT.Interval = 260; cutT.Tick += delegate { cutT.Stop(); keepH = 0; if (want) Follow(); }; }
        cutT.Stop(); cutT.Start();
        int need = Math.Max(old, h);
        if (need > keepH) { keepH = Math.Min(MAX, need + 80); Follow(); } else if (below) Follow();   // 알약 아래에 떴으면 윗변을 지킨다(판이 걸음마다 내려간다)
    }
    bool below = false; System.Windows.Forms.Timer cutT; int keepH = 0; Rectangle cut;
    // 알약 왼쪽 위에 맞춘다(오른쪽 끝이면 안으로). 알약이 움직이거나 커지면 따라간다
    public void Follow() {
        float sc = pill.CardScale; int m = plate ? (int)Math.Round(SIDE * sc) : 0, u = plate ? (int)Math.Round(UNDER * sc) : 0, h = Math.Max(cssH, keepH);
        bool above;
        Rectangle r = Alert.PeekRect(pill.CardAnchor, Px(W, cssH), Screen.FromControl(pill).WorkingArea, (int)Math.Round(Cfg.GAP * sc), out above); below = !above;
        Size full = Px(W, MAX); full.Width += 2 * m; full.Height += m + u;
        if (web.Size != full) web.Size = full;
        Rectangle w = new Rectangle(r.X - m, r.Bottom + u - full.Height, full.Width, full.Height);
        if (Bounds != w) SetBounds(w.X, w.Y, w.Width, w.Height);
        int top = Math.Max(0, full.Height - u - Px(W, h).Height - m);
        Rectangle c = new Rectangle(0, top, full.Width, full.Height - top);
        if (c != cut) { cut = c; var g = new Region(c); Region = g; }
    }
    public void KeepTop() { pill.Above(Handle); }
    public void PillSeen(bool on) { if (!want) return; if (on) { Follow(); if (!Visible) Show(); KeepTop(); } else Hide(); }

    // 키보드(알약 TakeKeys와 같은 길) — 쓰던 창을 기억했다가 돌려준다. 그사이 다른 창을 누르셨으면 안 건드린다
    IntPtr back = IntPtr.Zero; bool keysOn = false;
    void TakeKeys() {
        if (!Up) return;
        try {
            IntPtr f = Native.GetForegroundWindow();
            if (f != Handle) back = f == pill.Handle ? IntPtr.Zero : f;
            keysOn = true;
            Activate();
            KeepTop();
            web.Focus();
            if (web.CoreWebView2 != null) web.CoreWebView2.PostWebMessageAsString("{\"type\":\"keys-ok\"}");
        } catch (Exception) { }
    }
    void ReturnKeys() {
        if (!keysOn) return;
        keysOn = false;
        IntPtr b = back; back = IntPtr.Zero;
        if (b == IntPtr.Zero || Native.GetForegroundWindow() != Handle || !Native.IsWindowVisible(b) || Native.IsIconic(b)) return;
        Native.SetForegroundWindow(b);
    }
}

// ══════════════════════════════════════════════════════════════
static class Program {
    // 다시 켜기(업데이트 적용·되돌리기·처리 못 한 예외) — 새 프로세스는 `--wait <나>`로 내가 끝날 때까지 기다렸다가
    //   뮤텍스를 잡는다(안 기다리면 「이미 떠 있음」으로 조용히 물러난다).
    public static MethodInvoker BeforeExit;   // 알약이 등록 — 트레이 아이콘을 치운다(안 치우면 Exit 뒤 유령 아이콘이 남는다)
    public static void Relaunch() {
        try { if (BeforeExit != null) BeforeExit(); } catch (Exception) { }
        try {
            Process.Start(Application.ExecutablePath, "--wait " + Process.GetCurrentProcess().Id + (Cfg.Test ? " --test" : ""));   // 시험판은 시험판으로(안 붙이면 진짜 알약으로 떠서 진짜와 부딪힌다)
        } catch (Exception ex) { AppWin.EdgeLog("다시 켜기 실패: " + ex.Message + " — 지킴이(5분)가 켠다"); }
        Environment.Exit(0);
    }
    static int crashes = 0;
    static void OnCrash(Exception ex) {
        AppWin.EdgeLog("처리 못 한 예외: " + (ex == null ? "(없음)" : ex.GetType().Name + " " + ex.Message));
        if (Upd.Unconfirmed()) { Upd.Rollback("새 판에서 예외"); return; }
        // 켜자마자 죽는 걸 무한 반복하지 않게 — 첫 1분 안의 죽음은 지킴이(5분)에게 맡긴다
        if (++crashes > 1 || (DateTime.Now - Boot.At).TotalSeconds < 60) Environment.Exit(1);
        Relaunch();
    }

    [STAThread]
    static int Main(string[] args) {
        // 업데이트가 새로 만든 exe를 시험할 때 — 아무것도 띄우지 않고 부품 로드만 보고 끝(Upd.SelfTest)
        if (Array.IndexOf(args, "--selftest") >= 0) return Upd.SelfTestMain();
        // 4판 계산 자가 검사(tests/위젯알림.test.js가 부른다) — 창·뮤텍스·저장소 0, 결과는 표준 출력
        if (Array.IndexOf(args, "--logic") >= 0) return Logic.Run();
        Cfg.Test = Array.IndexOf(args, "--test") >= 0;   // 시험판 — 뮤텍스·저장소·창 이름·부르는 신호가 전부 이걸 본다(그래서 맨 먼저)
        int wi = Array.IndexOf(args, "--wait"), pid;
        if (wi >= 0 && wi + 1 < args.Length && int.TryParse(args[wi + 1], out pid)) {
            try { Process.GetProcessById(pid).WaitForExit(20000); } catch (Exception) { }   // 이미 끝났으면 예외 = 그냥 진행
        }
        // 지킴이(작업 스케줄러 5분, D11①)가 부른 것 — 살아 있으면 **아무것도 안 한다**(알약을 부르거나 앱을 열지 않는다)
        bool watch = Array.IndexOf(args, "--watch") >= 0;
        // 5판(10-24): 시작프로그램 바로가기가 부른 것도 살아 있으면 아무것도 안 한다.
        //   부팅 때 지킴이가 먼저 켜 두면, 윈도우가 1~6분 늦게 돌리는 자동 실행이 「두 번째 실행 = 고정 아이콘 클릭」으로 읽혀
        //   근태 앱 창(자정 잠금 뒤라 비밀번호 화면)을 혼자 열었다(유성 노트북 edge.log 최근 부팅 7번 중 지킴이가 먼저 켠 6번 전부, 바로가기가 먼저인 1번은 안 열림).
        bool startup = Array.IndexOf(args, AutoRun.ARG) >= 0;
        // 단일 인스턴스 — 두 번 실행하면 알약이 두 개 뜬다
        bool fresh;
        using (var mtx = new Mutex(true, "Global\\생각공작소_근태위젯" + (Cfg.Test ? "_시험" : ""), out fresh)) {
            if (!fresh && watch) return 0;
            if (!fresh && startup) { AppWin.EdgeLog("자동 실행 — 이미 떠 있어 그대로 둠"); return 0; }   // 부팅마다 한 번이라 남긴다(지킴이는 5분마다라 안 남김)
            if (!fresh) {
                // 이미 돌고 있다 → **먼저 뜬 알약을 부르고** 조용히 물러난다.
                //   구판은 그냥 return이라 작업표시줄 고정 아이콘을 눌러도 아무 반응이 없었다(2026-08-05).
                //   쓰는 사람에게 "반응 없음"은 고장과 구별되지 않는다.
                // ⚠️본선은 **창을 직접 찾아 보내는 것**이다(실측으로 확인한 길). 브로드캐스트(HWND_BROADCAST)는
                //   이 PC에서 알약에 도달하지 않았다(원인 미확인 — UIPI/브로드캐스트 필터 추정). 확인 안 된 길에
                //   본선을 걸지 않는다(24차-2 `storage` 이벤트에서 이미 같은 실수를 했다). 브로드캐스트는 백스톱으로만 남긴다.
                IntPtr first = Native.FindWindow(null, Cfg.PILL_TITLE);
                if (first != IntPtr.Zero) Native.PostMessage(first, Msg.Show, IntPtr.Zero, IntPtr.Zero);
                else if (Msg.Show != 0) Native.PostMessage(Native.HWND_BROADCAST, Msg.Show, IntPtr.Zero, IntPtr.Zero);
                return 0;
            }
            if (watch) AppWin.EdgeLog("지킴이가 다시 켬(꺼져 있었음)");
            if (startup) AppWin.EdgeLog("자동 실행으로 켬");
            // 처리 못 한 예외 = 기록하고 다시 켠다(구판은 .NET 오류 창이 떠 사람이 눌러야 했다). 새 판이면 옛 판으로 되돌린다
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate (object s, ThreadExceptionEventArgs e) { OnCrash(e.Exception); };
            AppDomain.CurrentDomain.UnhandledException += delegate (object s, UnhandledExceptionEventArgs e) { OnCrash(e.ExceptionObject as Exception); };
            Upd.LoadBad();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Session.Load();
            Pos.Load();
            AppPos.Load();
            Application.Run(new Pill());   // 환경 생성은 Pill.Load가 시작한다(동기화 컨텍스트가 선 뒤여야 함)
        }
        return 0;
    }
}
