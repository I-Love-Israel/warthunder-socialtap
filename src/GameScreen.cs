using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace WarThunderSocialTap
{
    /// <summary>Offline OCR of the foreground War Thunder window. Never sends game input.</summary>
    static class GameScreen
    {
        [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int max);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window, ref Point point);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);

        static readonly Queue<ScreenReading> readings = new Queue<ScreenReading>();
        static readonly ManualResetEvent StopEvent = new ManualResetEvent(false);
        static Thread worker;

        public static ScreenReading[] TakeReadings()
        {
            lock (readings)
            {
                ScreenReading[] result = readings.ToArray();
                readings.Clear();
                return result;
            }
        }

        public static void Start()
        {
            if (!Config.ReadGameScreen || worker != null) return;
            worker = new Thread(Run);
            worker.IsBackground = true;
            worker.Start();
        }

        public static void Stop() { StopEvent.Set(); }

        static void Run()
        {
            try
            {
                OcrEngine engine = OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"));
                if (engine == null) engine = OcrEngine.TryCreateFromUserProfileLanguages();
                if (engine == null) { Log.Write("Screen reading unavailable: no Windows OCR language installed"); return; }
                VehicleNames.Refresh();
                Log.Write("Automatic screen reading ready (local Windows OCR)");
                bool loggedFailure = false;
                do
                {
                    try
                    {
                        ScreenReading reading = Read(engine);
                        if (reading != null && (reading.Placement.HasValue || reading.Lineup.Length > 0))
                        {
                            lock (readings)
                            {
                                if (readings.Count >= 12) readings.Dequeue();
                                readings.Enqueue(reading);
                            }
                        }
                        loggedFailure = false;
                    }
                    catch (Exception ex)
                    {
                        if (!loggedFailure) Log.Write("Screen reading: " + ex.Message);
                        loggedFailure = true;
                    }
                } while (!StopEvent.WaitOne(Config.ScreenReadSeconds * 1000));
            }
            catch (Exception ex) { Log.Write("Screen reading unavailable: " + ex.Message); }
        }

        static ScreenReading Read(OcrEngine engine)
        {
            IntPtr window = GetForegroundWindow();
            var title = new StringBuilder(256);
            GetWindowText(window, title, title.Capacity);
            if (!title.ToString().StartsWith("War Thunder (", StringComparison.Ordinal) || IsIconic(window)) return null;
            Rect rect;
            var origin = new Point();
            if (!GetClientRect(window, out rect) || !ClientToScreen(window, ref origin)) return null;
            int width = rect.Right - rect.Left, height = rect.Bottom - rect.Top;
            if (width < 640 || height < 360) return null;
            DateTime capturedAt = DateTime.Now;
            using (var image = new Bitmap(width, height, PixelFormat.Format32bppArgb))
            {
                using (Graphics graphics = Graphics.FromImage(image))
                    graphics.CopyFromScreen(origin.X, origin.Y, 0, 0, image.Size, CopyPixelOperation.SourceCopy);
                if (GetForegroundWindow() != window) return null;
                return Recognize(image, capturedAt, engine, VehicleNames.All);
            }
        }

        internal static ScreenReading Recognize(Bitmap image, DateTime capturedAt, OcrEngine engine, Dictionary<string, string> names)
        {
            return ScreenParser.Parse(RecognizeLines(image, engine), capturedAt, names);
        }

        internal static List<ScreenLine> RecognizeLines(Bitmap image, OcrEngine engine)
        {
            double scale = Math.Min(1.0, (double)OcrEngine.MaxImageDimension / Math.Max(image.Width, image.Height));
            using (var resized = new Bitmap(image, new System.Drawing.Size((int)(image.Width * scale), (int)(image.Height * scale))))
            using (var stream = new MemoryStream())
            {
                resized.Save(stream, ImageFormat.Png);
                using (var input = new InMemoryRandomAccessStream())
                {
                    using (var writer = new DataWriter(input.GetOutputStreamAt(0)))
                    {
                        writer.WriteBytes(stream.ToArray());
                        Wait(writer.StoreAsync());
                        writer.DetachStream();
                    }
                    input.Seek(0);
                    var decoder = Wait(BitmapDecoder.CreateAsync(input));
                    using (SoftwareBitmap bitmap = Wait(decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied)))
                    {
                        OcrResult result = Wait(engine.RecognizeAsync(bitmap));
                        var lines = new List<ScreenLine>();
                        foreach (OcrLine line in result.Lines)
                        {
                            if (line.Words.Count == 0) continue;
                            lines.Add(new ScreenLine { Text = line.Text, Y = line.Words[0].BoundingRect.Y / resized.Height });
                        }
                        return lines;
                    }
                }
            }
        }

        static T Wait<T>(IAsyncOperation<T> operation)
        {
            try
            {
                DateTime deadline = DateTime.UtcNow.AddSeconds(10);
                while (operation.Status == AsyncStatus.Started)
                {
                    if (StopEvent.WaitOne(10) || DateTime.UtcNow > deadline)
                    {
                        operation.Cancel();
                        throw new TimeoutException("Windows OCR did not finish");
                    }
                }
                return operation.GetResults();
            }
            finally { operation.Close(); }
        }
    }
}
