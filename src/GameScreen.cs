using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace WarThunderSocialTap
{
    /// <summary>
    /// Reads text off the War Thunder window while it is in front, using Windows' built-in offline
    /// text recognition. It only looks (an ordinary screenshot of the window, kept in memory and
    /// thrown away); it never sends input to the game or touches the game process.
    /// </summary>
    static class GameScreen
    {
        [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }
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

        public static OcrEngine CreateEngine()
        {
            OcrEngine engine = OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"));
            return engine ?? OcrEngine.TryCreateFromUserProfileLanguages();
        }

        static void Run()
        {
            try
            {
                OcrEngine engine = CreateEngine();
                if (engine == null) { Log.Write("Screen reading unavailable: no Windows OCR language installed"); return; }
                VehicleNames.Refresh();
                MapNames.Refresh();
                Log.Write("Screen reading ready (local Windows OCR)");
                bool loggedFailure = false;
                do
                {
                    try
                    {
                        ScreenReading reading = Read(engine);
                        if (reading != null && (reading.MapName != null || reading.Placement.HasValue || reading.Lineup.Length > 0))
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
            IntPtr window = GameWindow.Foreground();
            if (window == IntPtr.Zero || IsIconic(window)) return null;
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
                if (GameWindow.Foreground() != window) return null; // something else came to the front mid-capture
                return Recognize(image, capturedAt, GameWindow.State(), engine, VehicleIndex.All());
            }
        }

        /// <summary>Everything the app reads from one picture of the game window.</summary>
        internal static ScreenReading Recognize(Bitmap image, DateTime capturedAt, string windowState, OcrEngine engine, IList<VehicleEntry> vehicles)
        {
            List<ScreenLine> lines = RecognizeText(image, new Rectangle(0, 0, image.Width, image.Height), 1.0, engine, false);
            ScreenReading reading = ScreenParser.Parse(lines, image.Width, image.Height, capturedAt, windowState);
            CardRows rows = ScreenParser.FindCardRows(lines, image.Height);
            if (rows != null && reading.RespawnScreen)
            {
                double topBr;
                List<string> ids = ScreenParser.ParseCards(RecognizeCardStrip(image, rows, engine), rows, vehicles, out topBr);
                reading.Lineup = ids.ToArray();
                if (topBr > 0) reading.LineupTopBr = topBr;
            }
            return reading;
        }

        /// <summary>
        /// The names on the vehicle cards are only about 10 pixels tall, too small to read reliably,
        /// so the strip is cut into three overlapping pieces and each is enlarged before recognition.
        /// </summary>
        internal static List<ScreenLine> RecognizeCardStrip(Bitmap image, CardRows rows, OcrEngine engine)
        {
            var words = new List<ScreenLine>();
            int top = Math.Max(0, (int)rows.Top), bottom = Math.Min(image.Height, (int)rows.Bottom);
            if (bottom - top < 12) return words;
            int pieceWidth = (int)(image.Width * 0.4);
            foreach (double start in new double[] { 0.0, 0.3, 0.6 })
            {
                var piece = new Rectangle((int)(image.Width * start), top, pieceWidth, bottom - top);
                double zoom = Math.Max(1.0, Math.Min(3.0, (OcrEngine.MaxImageDimension - 16.0) / piece.Width));
                words.AddRange(RecognizeText(image, piece, zoom, engine, true));
            }
            return words;
        }

        /// <summary>Recognises one area of the picture. Positions come back in pixels of the whole picture.</summary>
        internal static List<ScreenLine> RecognizeText(Bitmap image, Rectangle area, double zoom, OcrEngine engine, bool words)
        {
            double fit = Math.Min(1.0, (double)OcrEngine.MaxImageDimension / Math.Max(area.Width * zoom, area.Height * zoom));
            double scale = zoom * fit;
            int w = Math.Max(1, (int)(area.Width * scale)), h = Math.Max(1, (int)(area.Height * scale));
            using (var piece = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(piece))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(image, new Rectangle(0, 0, w, h), area, GraphicsUnit.Pixel);
                }
                using (var stream = new MemoryStream())
                {
                    piece.Save(stream, ImageFormat.Png);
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
                            var found = new List<ScreenLine>();
                            foreach (OcrLine line in result.Lines)
                            {
                                if (line.Words.Count == 0) continue;
                                if (words)
                                {
                                    foreach (OcrWord word in line.Words) found.Add(Place(word.Text, word.BoundingRect, word.BoundingRect, area, scale));
                                }
                                else
                                {
                                    Windows.Foundation.Rect first = line.Words[0].BoundingRect, box = first;
                                    foreach (OcrWord word in line.Words) box.Union(word.BoundingRect);
                                    found.Add(Place(line.Text, box, first, area, scale));
                                }
                            }
                            return found;
                        }
                    }
                }
            }
        }

        static ScreenLine Place(string text, Windows.Foundation.Rect box, Windows.Foundation.Rect first, Rectangle area, double scale)
        {
            var line = new ScreenLine();
            line.Text = text;
            line.X = area.X + box.X / scale;
            line.Y = area.Y + box.Y / scale;
            line.W = box.Width / scale;
            line.H = box.Height / scale;
            return line;
        }

        static T Wait<T>(IAsyncOperation<T> operation)
        {
            try
            {
                DateTime deadline = DateTime.UtcNow.AddSeconds(10);
                while (operation.Status == AsyncStatus.Started)
                {
                    if (StopEvent.WaitOne(5) || DateTime.UtcNow > deadline)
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
