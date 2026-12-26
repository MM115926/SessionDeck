# Captures the windows of a test instance without stealing the focus or touching the mouse.
param([Parameter(Mandatory)][int]$ProcessId, [Parameter(Mandatory)][string]$Out)
Add-Type -ReferencedAssemblies System.Drawing @'
using System; using System.Collections.Generic; using System.Drawing; using System.Runtime.InteropServices; using System.Text;
public static class Shot {
  delegate bool Each(IntPtr h, IntPtr p);
  [DllImport("user32.dll")] static extern bool EnumWindows(Each e, IntPtr p);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
  [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
  struct RECT { public int L, T, R, B; }
  public static List<string> Take(int pid, string prefix) {
    SetThreadDpiAwarenessContext((IntPtr)(-4));
    var files = new List<string>(); int n = 0;
    EnumWindows((h, _) => {
      int p; GetWindowThreadProcessId(h, out p); RECT r;
      if (p != pid || !IsWindowVisible(h) || !GetWindowRect(h, out r) || r.R - r.L < 60 || r.B - r.T < 30) return true;
      using (var b = new Bitmap(r.R - r.L, r.B - r.T)) {
        using (var g = Graphics.FromImage(b)) { var dc = g.GetHdc(); PrintWindow(h, dc, 2); g.ReleaseHdc(dc); }
        var f = prefix + "-" + (n++) + ".png"; b.Save(f); files.Add(f + " " + b.Width + "x" + b.Height);
      }
      return true; }, IntPtr.Zero);
    return files; } }
'@
[Shot]::Take($ProcessId, $Out)
