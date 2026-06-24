using System;
using System.Runtime.InteropServices;
using System.Threading;
namespace TftDeck {
  class T {
    [DllImport("user32.dll")] static extern IntPtr GetThreadDpiAwarenessContext();
    [DllImport("user32.dll")] static extern bool AreDpiAwarenessContextsEqual(IntPtr a, IntPtr b);
    [DllImport("user32.dll")] static extern uint GetDpiForSystem();
    static int Main() {
      Native.TrySetDpiAware();
      var ctx = GetThreadDpiAwarenessContext();
      foreach (var (name,val) in new[]{("UNAWARE",-1),("SYSTEM",-2),("PERMON",-3),("PERMON_V2",-4),("UNAWARE_GDISCALED",-5)})
        if (AreDpiAwarenessContextsEqual(ctx, new IntPtr(val))) Console.WriteLine($"awareness = {name}");
      Console.WriteLine($"system DPI = {GetDpiForSystem()} (96=100%)");

      // ---- The real plugin contract: store a point, then restore it exactly. ----
      Native.GetCursor(out int ox, out int oy);
      int pass=0, total=0;
      foreach (var (tx,ty) in new[]{(600,400),(800,500),(300,300)}) {
        total++;
        Native.MoveCursor(tx,ty); Thread.Sleep(20);
        Native.GetCursor(out int rx, out int ry);            // CALIBRATE records here
        Native.MoveCursor(900,600); Thread.Sleep(20);        // cursor goes elsewhere
        Native.MoveCursor(rx,ry);  Thread.Sleep(20);         // CLICK moves to stored point
        Native.GetCursor(out int fx, out int fy);            // verify
        bool ok = fx==rx && fy==ry;
        if(ok) pass++;
        Console.WriteLine($"  target({tx},{ty}) -> recorded({rx},{ry}) -> restored({fx},{fy})  {(ok?"OK":"MISMATCH")}");
      }
      Native.MoveCursor(ox,oy);
      Console.WriteLine($"store/restore round trips: {pass}/{total} exact");
      return pass==total ? 0 : 2;
    }
  }
}
