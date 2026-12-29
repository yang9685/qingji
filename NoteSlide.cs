using System.Runtime.InteropServices;

// A single native update positions and crops a fully rendered frame together.
sealed class NoteSlide : NativeWindow, IDisposable {
    readonly IntPtr dc, bitmap, original;
    bool shown;
    public NoteSlide(Form owner,Bitmap image){
        CreateHandle(new CreateParams {
            Parent=owner.Handle, Style=unchecked((int)0x80000000),
            ExStyle=0x80000|0x08000000|0x80|0x20 // layered, no activation, tool window, click through
        });
        dc=CreateCompatibleDC(IntPtr.Zero);
        bitmap=image.GetHbitmap(Color.FromArgb(34,41,51));
        original=SelectObject(dc,bitmap);
    }
    public bool Draw(Rectangle area,bool right,int width){
        var dest=new Point(right?area.Left:area.Right-width,area.Top);
        var size=new Size(width,area.Height);
        var source=new Point(right?area.Width-width:0,0);
        if(!UpdateLayeredWindow(Handle,IntPtr.Zero,ref dest,ref size,dc,ref source,0,IntPtr.Zero,4))return false;
        if(!shown){ShowWindow(Handle,4);shown=true;}
        return true;
    }
    public void Dispose(){
        DestroyHandle();
        SelectObject(dc,original);
        DeleteObject(bitmap);
        DeleteDC(dc);
    }
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr hwnd,IntPtr screen,ref Point dest,ref Size size,IntPtr src,ref Point origin,uint key,IntPtr blend,uint flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd,int state);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr source);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
}
