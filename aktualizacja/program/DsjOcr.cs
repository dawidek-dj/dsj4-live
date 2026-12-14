using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

public static class DsjWin {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
  [DllImport("user32.dll")] static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
  [StructLayout(LayoutKind.Sequential)] struct POINT { public int X; public int Y; }

  public static int ForegroundPid() {
    uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid); return (int)pid;
  }
  // klikniecie lewym przyciskiem w punkt ekranu; kursor wraca na swoje miejsce
  public static void Click(int x, int y) {
    POINT old; GetCursorPos(out old);
    SetCursorPos(x, y); System.Threading.Thread.Sleep(40);
    mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(50);
    mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(40);
    SetCursorPos(old.X, old.Y);
  }
  // klikniecie dla gry: kursor najpierw stoi nad przyciskiem (gra widzi najechanie), dluzsze wcisniecie,
  // a kursor ZOSTAJE na przycisku (powrot kursora od razu sprawial, ze gra brala klik za "Kontynuuj")
  public static void ClickStay(int x, int y) {
    SetCursorPos(x - 6, y); System.Threading.Thread.Sleep(60);
    SetCursorPos(x, y); System.Threading.Thread.Sleep(220);
    mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(120);
    mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(80);
  }
  // srednia kolorow w malym kwadracie ekranu (do sprawdzania ramek przyciskow)
  public static int[] Avg(int x, int y) {
    using (System.Drawing.Bitmap b = DsjOcr.Grab(x - 1, y - 1, 3, 3)) {
      int r = 0, g = 0, bl = 0;
      for (int yy = 0; yy < 3; yy++) for (int xx = 0; xx < 3; xx++) { System.Drawing.Color c = b.GetPixel(xx, yy); r += c.R; g += c.G; bl += c.B; }
      return new int[] { r / 9, g / 9, bl / 9 };
    }
  }
  // zrzut calego ekranu jako JPEG o polowie szerokosci
  public static byte[] ShotJpeg(int quality) {
    int w = GetSystemMetrics(0), h = GetSystemMetrics(1);
    using (System.Drawing.Bitmap full = DsjOcr.Grab(0, 0, w, h))
    using (System.Drawing.Bitmap small = new System.Drawing.Bitmap(full, new System.Drawing.Size(w / 2, h / 2)))
    using (System.IO.MemoryStream ms = new System.IO.MemoryStream()) {
      if (DsjOcr.Lost) throw new InvalidOperationException("ekran chwilowo niedostepny: " + DsjOcr.LastError);
      System.Drawing.Imaging.ImageCodecInfo jpg = null;
      foreach (System.Drawing.Imaging.ImageCodecInfo c in System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders()) if (c.MimeType == "image/jpeg") jpg = c;
      System.Drawing.Imaging.EncoderParameters ep = new System.Drawing.Imaging.EncoderParameters(1);
      ep.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
      small.Save(ms, jpg, ep);
      return ms.ToArray();
    }
  }
}

// Odczyt liczb pisanych czcionka gry: porownanie ksztaltu znakow z wzorcami.
public static class DsjOcr {
  const int GW = 7, GH = 11;
  static readonly List<char> tc = new List<char>();
  static readonly List<double[]> tf = new List<double[]>();
  static readonly string[] T = new string[] {
"(|4|17|0011/0111/1110/1100/1100/1100/1100/1100/1100/1100/1100/1100/1100/1100/1110/0111/0011",
"(|4|16|0111/1111/1100/1100/1100/1100/1100/1100/1100/1100/1100/1100/1100/1110/0111/0011",
"(|4|17|0011/0111/1110/1100/1100/1100/1100/1100/1100/1100/1100/1100/1100/1100/1110/0111/0011",
"(|4|16|0111/1111/1100/1100/1100/1100/1100/1100/1100/1100/1100/1100/1100/1110/0111/0011",
"(|5|18|00111/01111/11110/11100/11100/11100/11100/11100/11100/11100/11100/11100/11100/11100/11100/11110/01111/00111",
"(|4|18|0011/0111/1110/1100/1100/1100/1100/1100/1100/1100/1100/1100/1100/1100/1100/1110/0111/0011",
")|4|17|1100/1110/0111/0011/0011/0011/0011/0011/0011/0011/0011/0011/0011/0011/0111/1110/1100",
")|4|16|1110/0111/0011/0011/0011/0011/0011/0011/0011/0011/0011/0011/0011/0111/1110/1100",
")|4|17|1100/1110/1110/0111/0111/0111/0111/0111/0111/0111/0111/0111/0111/0111/1111/1110/1100",
")|4|16|1110/1110/0111/0111/0111/0111/0111/0111/0111/0111/0111/0111/0111/1111/1110/1100",
")|4|18|1100/1110/1111/0111/0011/0011/0011/0011/0011/0011/0011/0011/0011/0011/0111/1111/1110/1100",
")|4|18|1100/1110/0111/0011/0011/0011/0011/0011/0011/0011/0011/0011/0011/0011/0011/0111/1110/1100",
"0|10|17|0111111110/1111111111/1110000111/1110000111/1110000111/1110000111/1110000111/1110000111/1110000111/1110000111/1110000111/1110000111/1110000111/1110000111/1111001111/0111111110/0011111100",
"0|10|17|0111111110/1111111111/1110000111/1110000111/1110000111/1110000111/1110000111/1110000111/1110000111/1110000111/1110000111/1110000111/1110000111/1110000111/1111001111/0111111110/0011111100",
"0|9|17|001111100/011111110/111100111/111000011/111000011/111000011/111000011/111000011/111000011/111000011/111000011/111000011/111000011/111000011/111100111/011111110/001111100",
"0|9|16|011111110/111101111/110000011/110000011/110000011/110000011/110000011/110000011/110000011/110000011/110000011/110000011/110000011/111000111/011111110/001111100",
"0|9|16|011111110/111100111/111000011/111000011/111000011/111000011/111000011/111000011/111000011/111000011/111000011/111000011/111000011/111100111/011111110/001111100",
"0|9|17|001111100/011111110/111100111/111000011/111000011/111000011/111000011/111000011/111000011/111000011/111000011/111000011/111000011/111000011/111100111/011111110/001111100",
"1|6|17|011100/011100/111100/011100/001100/001100/001100/001100/001100/001100/001100/001100/001100/001100/001100/111111/111111",
"1|7|17|0111100/0111100/1111100/0011100/0011100/0011100/0011100/0011100/0011100/0011100/0011100/0011100/0011100/0011100/0011100/1111111/1111111",
"1|7|17|0111100/0111100/1111100/0011100/0011100/0011100/0011100/0011100/0011100/0011100/0011100/0011100/0011100/0011100/0011100/1111111/1111111",
"1|6|17|011100/011100/111100/011100/001100/001100/001100/001100/001100/001100/001100/001100/001100/001100/001100/111111/111111",
"1|7|17|0111100/0111100/1111100/0011100/0011100/0011100/0011100/0011100/0011100/0011100/0011100/0011100/0011100/0011100/0011100/1111111/1111111",
"1|7|17|0111000/0111000/1111000/0111000/0011000/0011000/0011000/0011000/0011000/0011000/0011000/0011000/0011000/0011000/0011100/1111110/1111111",
"2|9|17|011111110/111111111/111000111/000000011/000000011/000000011/000000111/000011110/000111100/001111000/011110000/111100000/111000000/110000000/110000000/111111111/111111111",
"2|10|17|0111111110/1111111111/1111000111/0000000011/0000000011/0000000111/0000001111/0000011110/0000111100/0001111000/0111110000/1111100000/1111000000/1110000000/1110000000/1111111111/1111111111",
"2|10|17|0111111100/1111111111/1110001111/0000000111/0000000111/0000000111/0000001111/0000011110/0001111100/0011111000/0111100000/1111000000/1110000000/1100000000/1100000000/1111111111/1111111111",
"2|9|17|011111110/111111111/111000111/000000011/000000011/000000011/000001111/000011110/000111100/001111000/011110000/111100000/111000000/110000000/110000000/111111111/111111111",
"2|8|17|01111100/11111110/11100111/11000011/00000011/00000011/00000111/00001111/00011110/00111100/01111000/11100000/11000000/11000000/11000000/11111111/11111111",
"2|9|18|001111100/011111110/111000111/110000011/000000011/000000011/000000111/000001111/000011110/000111100/001111000/011100000/111000000/110000000/110000000/110000000/111111111/111111111",
"3|10|17|0111111110/1111111111/1110001111/0000000111/0000000111/0000000111/0000001111/0011111110/0011111111/0000001111/0000000111/0000000111/0000000111/1110000111/1111001111/0111111110/0011111100",
"3|9|17|011111110/111111111/111000111/000000011/000000011/000000011/000000111/001111110/001111111/000000111/000000011/000000011/000000011/110000011/111000111/111111111/011111110",
"3|9|17|011111110/111111111/111000111/000000011/000000011/000000011/000000111/001111110/001111111/000000111/000000011/000000011/000000011/110000011/111000111/111111111/011111110",
"3|8|16|11111110/11100111/11000011/00000011/00000011/00000111/01111111/01111110/00000111/00000011/00000011/00000011/11000011/11100111/11111110/01111100",
"3|8|16|11111110/11100111/11000011/00000011/00000011/00000111/01111111/01111110/00000111/00000011/00000011/00000011/11000011/11100111/11111110/01111100",
"3|9|17|001111100/011111110/111000111/110000011/000000011/000000011/000000111/001111110/001111110/000000111/000000011/000000011/000000011/110000011/111000111/011111110/001111100",
"4|10|17|0111000110/0111000110/0111000110/1111000110/1110000110/1110000110/1110001110/1111111111/1111111111/0000001110/0000000110/0000000110/0000000110/0000000110/0000000110/0000000110/0000000110",
"4|8|17|11100110/11100110/11100110/11100110/11000110/11000110/11000110/11111111/11111111/00000110/00000110/00000110/00000110/00000110/00000110/00000110/00000110",
"4|8|17|11100110/11100110/11100110/11100110/11000110/11000110/11000110/11111111/11111111/00000110/00000110/00000110/00000110/00000110/00000110/00000110/00000110",
"4|9|17|011000110/011000110/011000110/011000110/110000110/110000110/110000110/111111111/111111111/000000110/000000110/000000110/000000110/000000110/000000110/000000110/000000110",
"4|8|17|11100110/11100110/11100110/11100110/11000110/11000110/11000110/11111111/11111111/00000110/00000110/00000110/00000110/00000110/00000110/00000110/00000110",
"4|10|18|0110001110/0110001110/0110001110/0110001110/1100001110/1100001110/1100001110/1111111111/1111111111/0000011110/0000001110/0000001110/0000001110/0000001110/0000001110/0000001110/0000001110/0000001110",
"5|10|17|1111111111/1111111111/1100000000/1100000000/1100000000/1110000000/1111111100/1111111110/0000001111/0000000111/0000000111/0000000111/0000000111/1100000111/1110001111/0111111110/0011111100",
"5|10|17|1111111111/1111111111/1110000000/1110000000/1110000000/1110000000/1111111100/1111111110/0000001111/0000000111/0000000111/0000000111/0000000111/1110000111/1111001111/0111111110/0011111100",
"5|10|17|1111111111/1111111111/1110000000/1110000000/1110000000/1110000000/1111111100/1111111110/0000001111/0000000111/0000000111/0000000111/0000000111/1110000111/1111001111/0111111110/0011111100",
"5|9|17|111111111/111111111/111000000/111000000/111000000/111000000/111111100/111111110/000000111/000000011/000000011/000000011/000000011/111000011/111100111/011111110/001111100",
"5|9|16|111111111/111000000/110000000/110000000/110000000/111111100/111111110/000000111/000000011/000000011/000000011/000000011/110000011/111000111/011111110/001111100",
"5|9|16|111111111/111000000/111000000/111000000/111000000/111111100/111111110/000000111/000000011/000000011/000000011/000000011/111000011/111100111/011111110/001111100",
"6|10|17|0111111111/1111111111/1111000011/1110000000/1110000000/1110000000/1111111100/1111111110/1110001111/1110000011/1110000011/1110000011/1110000011/1110000011/1111001111/0111111110/0011111100",
"6|9|17|001111110/011111111/111000011/110000000/110000000/110000000/111111100/111111110/110000111/110000011/110000011/110000011/110000011/110000011/111000111/011111110/001111100",
"6|9|18|001111110/011111111/111000011/110000000/110000000/110000000/111000000/111111110/111111111/110000011/110000011/110000011/110000011/110000011/110000011/111000111/011111110/001111100",
"6|9|18|011111110/111111111/111000111/110000000/110000000/110000000/111111100/111111110/111111111/110000111/110000011/110000011/110000011/110000011/111000111/111111111/111111110/011111100",
"6|10|18|0011111110/0111111111/1111000111/1110000000/1110000000/1110000000/1111111100/1111111110/1111111111/1110001111/1110000111/1110000111/1110000111/1110000111/1110000111/1111001111/0111111110/0011111100",
"7|10|17|1111111111/1111111111/0000000111/0000000111/0000000111/0000001111/0000011110/0000111100/0001111000/0001110000/0001100000/0001100000/0001100000/0001100000/0001100000/0001100000/0001100000",
"7|10|17|1111111111/1111111111/0000000011/0000000011/0000000111/0000001111/0000011110/0000111100/0001111000/0001110000/0001110000/0001110000/0001110000/0001110000/0001110000/0001110000/0001110000",
"7|10|17|1111111111/1111111111/0000000111/0000000111/0000000111/0000001111/0000011110/0000111100/0001111000/0001110000/0001100000/0001100000/0001100000/0001100000/0001100000/0001100000/0001100000",
"8|9|18|001111100/011111110/111000111/110000011/110000011/110000011/111000111/111111111/011111110/111101111/111000011/110000011/110000011/110000011/110000011/111000111/011111110/001111100",
"8|10|17|0111111100/1111111110/1110001111/1100000111/1100000111/1100000111/1110001111/1111111110/0111111110/1111001111/1100000111/1100000111/1100000111/1100000111/1110001111/1111111110/0111111100",
"8|10|18|0011111100/0111111110/1111001111/1110000111/1110000111/1110000111/1111001111/1111111111/0111111110/1111001111/1110000111/1110000111/1110000111/1110000111/1110000111/1111111111/0111111110/0011111100",
"8|9|18|001111100/111111110/111001111/110000011/110000011/110000011/111000111/111111111/011111110/111111111/111000111/110000011/110000011/110000011/111000011/111101111/011111110/001111100",
"9|10|17|0111111110/1111111111/1110001111/1100000111/1100000111/1110000111/1111000111/0111111111/0011111111/0000000111/0000000111/0000000111/0000000111/0000000111/1100001111/1111111110/0111111100",
"9|10|17|0111111110/1111111111/1110001111/1110000111/1110000111/1110000111/1111000111/0111111111/0011111111/0000000111/0000000111/0000000111/0000000111/0000000111/1110001111/1111111110/0111111100",
"9|9|17|001111100/011111110/111001111/110000011/110000011/110000011/111000011/011111111/001111111/000000011/000000011/000000011/000000011/000000011/110000111/111111110/011111100",
"9|9|16|011111110/111101111/110000011/110000011/110000011/111000011/011111111/001111111/000000011/000000011/000000011/000000011/000000011/110000111/111111110/011111100",
"9|9|16|011111110/111001111/110000111/110000011/110000011/111000011/111111111/001111111/000000111/000000011/000000011/000000011/000000011/110000111/111111110/011111100",
"9|10|18|0011111100/0111111110/1111001111/1100000111/1100000111/1100000111/1110000111/1111111111/0111111111/0000000111/0000000111/0000000111/0000000111/0000000111/0000000111/1110001111/1111111110/0111111100",
"H|9|18|110000011/110000011/110000011/110000011/110000011/110000011/110000011/111111111/111111111/111000111/110000011/110000011/110000011/110000011/110000011/110000011/110000011/110000011",
"H|9|18|110000011/110000011/110000011/110000011/110000011/110000011/110000011/111111111/111111111/111000111/110000011/110000011/110000011/110000011/110000011/110000011/110000011/110000011",
"H|9|18|110000011/110000011/110000011/110000011/110000011/110000011/110000011/111111111/111111111/111000111/110000011/110000011/110000011/110000011/110000011/110000011/110000011/110000011",
"H|9|18|110000011/110000011/110000011/110000011/110000011/110000011/110000011/111111111/111111111/111000111/110000011/110000011/110000011/110000011/110000011/110000011/110000011/110000011",
"S|10|18|0011111000/0111111110/1111001111/1110000111/1110000000/1110000000/1110000000/1111111100/0111111110/0000001111/0000000111/0000000111/0000000111/1110000111/1110000111/1111001111/0111111110/0011111100",
"S|10|18|0011111000/0111111110/1111001111/1110000011/1110000000/1110000000/1111000000/1111111100/0111111110/0000001111/0000000111/0000000011/0000000011/1110000011/1110000011/1111001111/0111111110/0011111100",
"S|10|18|0011111000/0111111110/1111001111/1110000111/1110000000/1110000000/1110000000/1111111100/0111111110/0000001111/0000000111/0000000111/0000000111/1110000111/1110000111/1111001111/0111111110/0011111100",
"S|10|18|0011111000/0111111110/1111001111/1110000011/1110000000/1110000000/1111000000/1111111100/0111111110/0000001111/0000000111/0000000011/0000000011/1110000011/1110000011/1111001111/0111111110/0011111100",
"m|13|13|1100111011100/1111111111110/1111111111111/1110011100111/1100011100111/1100011100111/1100011100111/1100011100111/1100011100111/1100011100111/1100011100111/1100011100111/1100011100111",
"m|13|13|1100111011100/1111111111110/1111111111111/1110011100111/1100011100111/1100011100111/1100011100111/1100011100111/1100011100111/1100011100111/1100011100111/1100011100111/1100011100111",
"m|11|12|11111111110/11111111111/11001110011/11001110011/11001110011/11001110011/11001110011/11001110011/11001110011/11001110011/11001110011/11001110011",
"m|11|12|11011101110/11111111111/11001110011/11001110011/11001110011/11001110011/11001110011/11001110011/11001110011/11001110011/11001110011/11001110011",
"m|12|12|111111111110/111111111111/110011100111/110001100011/110001100011/110001100011/110001100011/110001100011/110001100011/110001100011/110001100011/110001100011",
"m|12|12|111111011100/111111111111/111011110111/110001100011/110001100011/110001100011/110001100011/110001100011/110001100011/110001100011/110001100011/110001100011"
  };

  static DsjOcr() {
    foreach (string t in T) {
      string[] p = t.Split('|');
      string[] rows = p[3].Split('/');
      int w = rows[0].Length, h = rows.Length;
      bool[,] m = new bool[h, w];
      for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) m[y, x] = rows[y][x] == '1';
      tc.Add(p[0][0]);
      tf.Add(Feat(m, 0, w, 0, h, 17.0));
    }
  }

  [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
  [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
  [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr d, int dx, int dy, int w, int h, IntPtr s, int sx, int sy, uint rop);
  [DllImport("user32.dll")] static extern uint GetGuiResources(IntPtr proc, uint flags);
  [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();

  // Stan kopiowania ekranu. Windows odbiera programom dostep do ekranu, gdy pokazuje inny pulpit
  // (blokada, okno UAC "Czy zezwolic...", Ctrl+Alt+Del, wygaszacz) albo gdy gra przelacza tryb ekranu.
  // Wtedy CopyFromScreen rzuca "Nieprawidlowe dojscie". Zamiast bledu: druga proba przez GetDC/BitBlt,
  // a gdy i ta sie nie uda, czarny obraz i flaga Lost (program czeka i sam wznawia odczyt).
  public static volatile bool Lost = false;
  public static int LostCount = 0;
  public static string LastError = "";
  public static int GdiHandles() { try { return (int)GetGuiResources(GetCurrentProcess(), 0); } catch { return -1; } }

  static bool BlitFromScreen(Bitmap b, int x, int y) {
    IntPtr scr = GetDC(IntPtr.Zero);
    if (scr == IntPtr.Zero) return false;
    try {
      using (Graphics g = Graphics.FromImage(b)) {
        IntPtr hdc = g.GetHdc();
        try { return BitBlt(hdc, 0, 0, b.Width, b.Height, scr, x, y, 0x00CC0020 | 0x40000000); }
        finally { g.ReleaseHdc(hdc); }
      }
    } finally { ReleaseDC(IntPtr.Zero, scr); }
  }

  // Zrzut fragmentu ekranu; nigdy nie rzuca wyjatku przy utracie ekranu (patrz Lost).
  public static Bitmap Grab(int x, int y, int w, int h) {
    Bitmap b = new Bitmap(Math.Max(1, w), Math.Max(1, h));
    try {
      using (Graphics g = Graphics.FromImage(b)) { g.CopyFromScreen(x, y, 0, 0, new Size(b.Width, b.Height)); }
      Lost = false;
      return b;
    } catch (Exception e1) {
      LastError = e1.Message;
      try { if (BlitFromScreen(b, x, y)) { Lost = false; return b; } } catch (Exception e2) { LastError = e1.Message + " / " + e2.Message; }
      // czarny obraz zamiast wyjatku: odczyty po prostu nic nie znajda
      try { using (Graphics g = Graphics.FromImage(b)) { g.Clear(Color.Black); } } catch { }
      if (!Lost) LostCount++;
      Lost = true;
      return b;
    }
  }

  public static bool[,] Mask(Bitmap b) {
    int w = b.Width, h = b.Height;
    BitmapData d = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
    int stride = d.Stride;
    byte[] buf = new byte[stride * h];
    try { Marshal.Copy(d.Scan0, buf, 0, buf.Length); } finally { b.UnlockBits(d); }
    bool[,] m = new bool[h, w];
    for (int y = 0; y < h; y++) {
      int row = y * stride;
      for (int x = 0; x < w; x++) {
        int i = row + x * 4;
        byte bb = buf[i], gg = buf[i + 1], rr = buf[i + 2];
        m[y, x] = rr > 185 && gg > 185 && bb > 185;
      }
    }
    return m;
  }

  public static int WhiteCount(Bitmap b) {
    bool[,] m = Mask(b); int n = 0;
    foreach (bool v in m) if (v) n++;
    return n;
  }

  static double[] Feat(bool[,] m, int x0, int x1, int y0, int y1, double lineH) {
    int w = x1 - x0, h = y1 - y0;
    double[] v = new double[GW * GH + 2];
    int k = 0;
    for (int gy = 0; gy < GH; gy++)
      for (int gx = 0; gx < GW; gx++) {
        double ya = gy * (double)h / GH, yb = (gy + 1) * (double)h / GH;
        double xa = gx * (double)w / GW, xb = (gx + 1) * (double)w / GW;
        int ys = (int)ya, ye = Math.Max(ys + 1, (int)Math.Ceiling(yb));
        int xs = (int)xa, xe = Math.Max(xs + 1, (int)Math.Ceiling(xb));
        int s = 0, n = 0;
        for (int y = ys; y < ye && y < h; y++)
          for (int x = xs; x < xe && x < w; x++) { if (m[y0 + y, x0 + x]) s++; n++; }
        v[k++] = n > 0 ? (double)s / n : 0;
      }
    v[k++] = (double)w / h * 0.8;
    v[k++] = h / lineH * 1.5;
    return v;
  }

  static char Classify(double[] f) {
    double best = double.MaxValue; char bc = '?';
    for (int i = 0; i < tf.Count; i++) {
      double d = 0; double[] t = tf[i];
      for (int j = 0; j < f.Length; j++) { double e = f[j] - t[j]; d += e * e; }
      if (d < best) { best = d; bc = tc[i]; }
    }
    return bc;
  }

  public static string Read(Bitmap b) {
    bool[,] m = Mask(b);
    int H = m.GetLength(0), W = m.GetLength(1);
    List<int[]> gl = new List<int[]>();
    int x = 0;
    while (x < W) {
      bool any = false;
      for (int y = 0; y < H; y++) if (m[y, x]) { any = true; break; }
      if (!any) { x++; continue; }
      int s = x;
      while (x < W) {
        bool a2 = false;
        for (int y = 0; y < H; y++) if (m[y, x]) { a2 = true; break; }
        if (!a2) break;
        x++;
      }
      int top = H, bot = -1;
      for (int y = 0; y < H; y++) for (int xx = s; xx < x; xx++) if (m[y, xx]) { if (y < top) top = y; if (y > bot) bot = y; }
      gl.Add(new int[] { s, x, top, bot + 1 });
    }
    if (gl.Count == 0) return "";
    int lineH = 0, baseY = 0;
    foreach (int[] g in gl) { lineH = Math.Max(lineH, g[3] - g[2]); baseY = Math.Max(baseY, g[3]); }
    double lh = lineH >= 12 ? lineH : 17.0;
    double gap = Math.Max(6.0, lh * 0.42);
    StringBuilder sb = new StringBuilder();
    int prev = -1;
    foreach (int[] g in gl) {
      if (prev >= 0 && g[0] - prev > gap) sb.Append(' ');
      int gw = g[1] - g[0], gh = g[3] - g[2];
      char ch;
      int rise = baseY - g[3];
      if (gh > lh * 0.22 && gh < lh * 0.6 && rise >= lh * 0.38) {
        ch = '*';                                   // maly znak wysoko nad linia: gwiazdka (upadek)
      } else if (gh <= Math.Max(4, lh * 0.3)) {
        if (baseY - g[3] <= Math.Max(3, lh * 0.2)) ch = '.';
        else if (gw >= Math.Max(4, lh * 0.3)) ch = '-';
        else ch = '?';
      } else if (gh < lh * 0.6) {
        ch = '+';
      } else {
        ch = Classify(Feat(m, g[0], g[1], g[2], g[3], lh));
      }
      sb.Append(ch);
      prev = g[1];
    }
    return sb.ToString();
  }

  public static string ReadScreen(int x, int y, int w, int h) {
    using (Bitmap b = Grab(x, y, w, h)) { return Read(b); }
  }

  public static string ReadFile(string path, int x, int y, int w, int h) {
    using (Bitmap src = new Bitmap(path))
    using (Bitmap b = src.Clone(new Rectangle(x, y, w, h), src.PixelFormat)) { return Read(b); }
  }
  public static int WhiteFile(string path, int x, int y, int w, int h) {
    using (Bitmap src = new Bitmap(path))
    using (Bitmap b = src.Clone(new Rectangle(x, y, w, h), src.PixelFormat)) { return WhiteCount(b); }
  }
}

// Kierunek wiatru: program uczy sie, jak wyglada strzalka przy wietrze w plecy (+1) i pod narty (-1).
// Etykiete daje kolor ramki "Wiatr" po wyladowaniu. Przewidywanie: k najblizszych zapamietanych strzalek.
public static class DsjWind {
  const int FW = 16, FH = 10;
  static readonly List<double[]> lib = new List<double[]>();
  static readonly List<int> lab = new List<int>();
  static string file;

  public static double[] Feature(Bitmap b) {
    int w = b.Width, h = b.Height;
    double[] f = new double[FW * FH];
    int[] n = new int[FW * FH];
    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) {
      Color c = b.GetPixel(x, y);
      int mx = Math.Max(c.R, Math.Max(c.G, c.B)), mn = Math.Min(c.R, Math.Min(c.G, c.B));
      double v = (mn > 110 && mx - mn < 45) ? mn / 255.0 : 0.0;
      int k = (y * FH / h) * FW + (x * FW / w);
      f[k] += v; n[k]++;
    }
    for (int i = 0; i < f.Length; i++) if (n[i] > 0) f[i] /= n[i];
    return f;
  }
  public static int Count { get { return lib.Count; } }
  public static void Load(string path) {
    file = path; lib.Clear(); lab.Clear();
    if (!System.IO.File.Exists(path)) return;
    foreach (string line in System.IO.File.ReadAllLines(path)) {
      string[] p = line.Split(';'); if (p.Length != 2) continue;
      string[] v = p[1].Split(','); if (v.Length != FW * FH) continue;
      double[] f = new double[v.Length];
      for (int i = 0; i < v.Length; i++) f[i] = double.Parse(v[i], System.Globalization.CultureInfo.InvariantCulture);
      lib.Add(f); lab.Add(int.Parse(p[0]));
    }
  }
  public static void Add(double[] f, int sign) {
    if (f == null || sign == 0) return;
    lib.Add(f); lab.Add(sign > 0 ? 1 : -1);
    while (lib.Count > 400) { lib.RemoveAt(0); lab.RemoveAt(0); }
    if (file == null) return;
    StringBuilder sb = new StringBuilder();
    for (int i = 0; i < lib.Count; i++) {
      sb.Append(lab[i]).Append(';');
      for (int j = 0; j < lib[i].Length; j++) { if (j > 0) sb.Append(','); sb.Append(lib[i][j].ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)); }
      sb.Append('\n');
    }
    System.IO.File.WriteAllText(file, sb.ToString());
  }
  // asymetria strzalki: srodek ciezkosci jasnych pikseli wzgledem srodka jej szerokosci (-1..1).
  // Grot jest szerszy niz trzon, wiec znak mowi, w ktora strone strzalka wskazuje; zwiazek ze znakiem
  // przelicznika wiatru program uczy sie po kazdym skoku (wystarcza 3 zgodne skoki, nie zalezy od tla skoczni)
  static readonly List<double> asv = new List<double>();
  static readonly List<int> asl = new List<int>();
  static string afile;
  public static double Asym(Bitmap b) {
    int w = b.Width, h = b.Height, n = 0, minx = w, maxx = -1; double sx = 0;
    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) {
      Color c = b.GetPixel(x, y);
      int mx = Math.Max(c.R, Math.Max(c.G, c.B)), mn = Math.Min(c.R, Math.Min(c.G, c.B));
      if (mn > 110 && mx - mn < 45) { n++; sx += x; if (x < minx) minx = x; if (x > maxx) maxx = x; }
    }
    if (n < 30 || maxx - minx < w * 0.15) return 0;
    double half = (maxx - minx) / 2.0, mid = (minx + maxx) / 2.0;
    return (sx / n - mid) / half;
  }
  public static int AsymCount { get { return asv.Count; } }
  public static void LoadAsym(string path) {
    afile = path; asv.Clear(); asl.Clear();
    if (!System.IO.File.Exists(path)) return;
    foreach (string line in System.IO.File.ReadAllLines(path)) {
      string[] p = line.Split(';'); if (p.Length != 2) continue;
      asl.Add(int.Parse(p[0])); asv.Add(double.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture));
    }
  }
  public static void AddAsym(double a, int sign) {
    if (sign == 0 || Math.Abs(a) < 0.02) return;
    asv.Add(a); asl.Add(sign > 0 ? 1 : -1);
    while (asv.Count > 200) { asv.RemoveAt(0); asl.RemoveAt(0); }
    if (afile == null) return;
    StringBuilder sb = new StringBuilder();
    for (int i = 0; i < asv.Count; i++) sb.Append(asl[i]).Append(';').Append(asv[i].ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
    System.IO.File.WriteAllText(afile, sb.ToString());
  }
  // +1 w plecy, -1 pod narty, 0 = nie wiadomo
  public static int PredictAsym(double a) {
    if (Math.Abs(a) < 0.02) return 0;
    int agree = 0, all = 0;
    for (int i = 0; i < asv.Count; i++) { all++; if (Math.Sign(asv[i]) == asl[i]) agree++; }
    // za malo probek: grot strzalki (wiecej jasnych pikseli) po prawej = wiatr w plecy (sprawdzone na zdjeciu z gry)
    if (all < 3) return Math.Sign(a);
    double r = (double)agree / all;
    if (r >= 0.8) return Math.Sign(a);
    if (r <= 0.2) return -Math.Sign(a);
    return 0;
  }
  // wynik: od -1 (pod narty) do +1 (w plecy); 0 = nie wiadomo
  public static double Predict(double[] f) {
    if (f == null || lib.Count == 0) return 0;
    List<KeyValuePair<double, int>> d = new List<KeyValuePair<double, int>>();
    for (int i = 0; i < lib.Count; i++) {
      double s = 0; for (int j = 0; j < f.Length; j++) { double e = f[j] - lib[i][j]; s += e * e; }
      if (s <= 0.64) d.Add(new KeyValuePair<double, int>(s, lab[i]));   // tylko strzalki naprawde podobne
    }
    if (d.Count == 0) return 0;
    d.Sort((x, y) => x.Key.CompareTo(y.Key));
    int k = Math.Min(5, d.Count), sum = 0;
    for (int i = 0; i < k; i++) sum += d[i].Value;
    return (double)sum / k;
  }

}

// Powtorka skoku: w trakcie lotu co ~0,25 s mala klatka ekranu (320x180, GDI StretchBlt w tle).
// Po skoku klatki laduja w siatce 3 kolumn pod zrzutem ekranu wyniku (jeden plik JPEG = jedna wiadomosc).
// Mierzy czas klatki i zuzycie procesora przez program, zeby nie obciazac komputera.
public static class DsjReplay {
  [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
  [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
  [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
  [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
  [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
  [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
  [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
  [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
  [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr d, int dx, int dy, int dw, int dh, IntPtr s, int sx, int sy, int sw, int sh, uint rop);
  // klatki nagrywane w 448x252 i od razu sciskane do JPEG (malo pamieci nawet przy 25 s nagrania)
  public const int FW = 448, FH = 252, TOPW = 960, TOPH = 540;
  static readonly object L = new object();
  static readonly List<byte[]> frames = new List<byte[]>();
  static System.Threading.Timer timer;
  static int busy = 0, maxFrames = 300, ticks = 0, grabbed = 0, interval = 83;
  static double sumMs = 0;
  static TimeSpan cpu0; static DateTime t0; static double cpuPct = 0, wallS = 0;
  static ImageCodecInfo jpgCodec;
  public static string Spec = "";

  public static bool Running { get { return timer != null; } }
  public static int Count { get { lock (L) { return frames.Count; } } }
  public static double AvgMs { get { return grabbed > 0 ? sumMs / grabbed : 0; } }
  public static double CpuPct { get { return cpuPct; } }
  public static double Seconds { get { return wallS; } }

  static ImageCodecInfo Jpg() {
    if (jpgCodec == null) foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders()) if (c.MimeType == "image/jpeg") jpgCodec = c;
    return jpgCodec;
  }
  static byte[] ToJpeg(Bitmap b, int q) {
    EncoderParameters ep = new EncoderParameters(1);
    ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)q);
    using (System.IO.MemoryStream ms = new System.IO.MemoryStream()) { b.Save(ms, Jpg(), ep); return ms.ToArray(); }
  }
  static Bitmap GrabSmall() {
    int sw = DsjWin.GetSystemMetrics(0), sh = DsjWin.GetSystemMetrics(1);
    IntPtr scr = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(scr), bmp = CreateCompatibleBitmap(scr, FW, FH);
    IntPtr old = SelectObject(mem, bmp);
    try {
      SetStretchBltMode(mem, 3);   // COLORONCOLOR: najszybszy tryb skalowania
      StretchBlt(mem, 0, 0, FW, FH, scr, 0, 0, sw, sh, 0x00CC0020);
      SelectObject(mem, old);
      return Image.FromHbitmap(bmp);
    } finally { DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, scr); }
  }
  static void Tick(object o) {
    if (System.Threading.Interlocked.Exchange(ref busy, 1) == 1) return;
    try {
      ticks++;
      if ((DateTime.UtcNow - t0).TotalSeconds > 25) { Stop(); return; }   // bezpiecznik: najwyzej 25 s nagrywania
      System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
      byte[] jb;
      using (Bitmap b = GrabSmall()) { jb = ToJpeg(b, 85); }
      w.Stop(); sumMs += w.Elapsed.TotalMilliseconds; grabbed++;
      lock (L) { frames.Add(jb); while (frames.Count > maxFrames) frames.RemoveAt(0); }
    } catch { } finally { System.Threading.Interlocked.Exchange(ref busy, 0); }
  }
  public static void Start(int intervalMs, int max) {
    Stop();
    lock (L) { frames.Clear(); }
    maxFrames = Math.Max(4, max); interval = Math.Max(40, intervalMs); ticks = 0; grabbed = 0; sumMs = 0; cpuPct = 0; wallS = 0; Spec = "";
    cpu0 = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime; t0 = DateTime.UtcNow;
    timer = new System.Threading.Timer(Tick, null, 0, interval);
  }
  public static void Stop() {
    System.Threading.Timer t = timer; timer = null;
    if (t == null) return;
    t.Dispose();
    wallS = (DateTime.UtcNow - t0).TotalSeconds;
    double cpu = (System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - cpu0).TotalSeconds;
    cpuPct = wallS > 0 ? 100.0 * cpu / wallS : 0;
  }
  public static void Clear() { Stop(); lock (L) { frames.Clear(); } }

  // jedna proba sklejenia: klatki fw x fh, jakosc q; slow = ile pierwszych klatek (rozbieg) wzietych co druga,
  // step = co ktora klatke brac w ogole. Wynik: JPEG i opis dla tablicy.
  static byte[] Compose(List<byte[]> src, Bitmap tb, int fw, int fh, int q, int slow, int step, out string spec) {
    List<int> pick = new List<int>();
    for (int i = 0; i < src.Count; i += step) { if (i < slow && ((i / step) % 2) == 1) continue; pick.Add(i); }
    int slowPicked = 0; foreach (int i in pick) if (i < slow) slowPicked++;
    int n = pick.Count, cols = Math.Max(1, 1920 / fw), rows = (n + cols - 1) / cols;
    using (Bitmap outb = new Bitmap(fw * cols, TOPH + rows * fh, PixelFormat.Format24bppRgb))
    using (Graphics g = Graphics.FromImage(outb)) {
      g.Clear(Color.Black);
      g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
      if (tb != null) g.DrawImage(tb, new Rectangle(0, 0, TOPW, TOPH));
      for (int k = 0; k < n; k++) {
        using (System.IO.MemoryStream ms = new System.IO.MemoryStream(src[pick[k]]))
        using (Bitmap fb = new Bitmap(ms)) {
          g.DrawImage(fb, new Rectangle((k % cols) * fw, TOPH + (k / cols) * fh, fw, fh));
        }
      }
      // pola: klatki.kolumny.szer.wys.gora.odstep_ms.klatki_rozbiegu_o_podwojnym_czasie
      spec = n + "." + cols + "." + fw + "." + fh + "." + TOPH + "." + (interval * step) + "." + slowPicked;
      return ToJpeg(outb, q);
    }
  }
  // top: zrzut ekranu wyniku (JPEG z ShotJpeg) albo null = zrzut teraz.
  // Caly skok (od startu z belki): przy za duzym pliku kolejno nizsza jakosc, rzadsze klatki na rozbiegu, mniejsze klatki, rzadsze klatki wszedzie.
  public static byte[] Build(byte[] top, int quality, int maxBytes) {
    Stop();
    List<byte[]> src;
    lock (L) { src = new List<byte[]>(frames); frames.Clear(); }
    if (src.Count < 4) return null;
    Bitmap tb = null;
    try {
      try {
        // kopia obrazu: Bitmap z MemoryStream wymaga otwartego strumienia az do konca uzycia
        if (top != null) { using (System.IO.MemoryStream ms0 = new System.IO.MemoryStream(top)) using (Bitmap t0b = new Bitmap(ms0)) { tb = new Bitmap(t0b); } }
        else { int w = DsjWin.GetSystemMetrics(0), h = DsjWin.GetSystemMetrics(1); tb = DsjOcr.Grab(0, 0, w, h); if (DsjOcr.Lost) { tb.Dispose(); tb = null; } }
      } catch { tb = null; }
      int slow = (int)(src.Count * 0.4);
      int[][] tries = new int[][] {
        new int[] { FW, FH, quality, 0, 1 }, new int[] { FW, FH, quality - 15, 0, 1 },
        new int[] { FW, FH, quality - 15, slow, 1 }, new int[] { 384, 216, quality - 15, slow, 1 },
        new int[] { 384, 216, 45, slow, 1 }, new int[] { 384, 216, 45, 0, 2 }, new int[] { 320, 180, 40, 0, 2 }, new int[] { 320, 180, 35, 0, 3 } };
      byte[] res = null;
      foreach (int[] t in tries) {
        string sp;
        res = Compose(src, tb, t[0], t[1], Math.Max(30, t[2]), t[3], t[4], out sp);
        Spec = sp;
        if (maxBytes <= 0 || res.Length <= maxBytes) break;
      }
      return res;
    } finally { if (tb != null) tb.Dispose(); }
  }
}
