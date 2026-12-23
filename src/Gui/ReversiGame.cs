using Ebonite.Rules;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Color = Microsoft.Xna.Framework.Color;
using ButtonState = Microsoft.Xna.Framework.Input.ButtonState;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace OasisReversi;

internal sealed class ReversiGame : Game
{
    private readonly GraphicsDeviceManager graphics;
    private readonly EngineSpec spec;
    private readonly string? smokeImage;
    private SpriteBatch batch = null!;
    private Texture2D pixel = null!, disc = null!, slab = null!;
    private readonly Dictionary<(string Text, int Size), Texture2D> labels = new();
    private EngineClient? engine;
    private Position position = Position.Empty;
    private readonly List<RecordedMove> transcript = [];
    private DateTimeOffset started;
    private readonly CancellationTokenSource closing = new();
    private Task<EngineClient>? connecting;
    private Task<(int Square, double Elapsed)>? thinking;
    private Task<string>? sending;
    private MouseState previous;
    private string status = "エンジン接続中";
    private bool saved;
    private int selectedWidth = 8, selectedHeight = 8, selectedBlueStock = -1, selectedAmberStock = -1;
    private string configurationError = "";
    private int Cell => 560 / Math.Max(position.Width, position.Height);
    private int Left => 56 + (560 - Cell * position.Width) / 2;
    private int Top => 66 + (560 - Cell * position.Height) / 2;
    private static readonly Rectangle WidthMinus = new(670, 345, 44, 36), WidthPlus = new(778, 345, 44, 36);
    private static readonly Rectangle HeightMinus = new(670, 385, 44, 36), HeightPlus = new(778, 385, 44, 36);
    private static readonly Rectangle BlueMinus = new(670, 425, 44, 36), BluePlus = new(778, 425, 44, 36);
    private static readonly Rectangle AmberMinus = new(670, 465, 44, 36), AmberPlus = new(778, 465, 44, 36);
    private static readonly Rectangle ResetButton = new(670, 590, 310, 54);

    public ReversiGame(EngineSpec spec, string? smokeImage = null)
    {
        this.spec = spec;
        selectedWidth = Math.Clamp(int.Parse(spec.Options?.GetValueOrDefault("BoardWidth", "8") ?? "8"), 1, 19);
        selectedHeight = Math.Clamp(int.Parse(spec.Options?.GetValueOrDefault("BoardHeight", "8") ?? "8"), 1, 19);
        selectedBlueStock = int.Parse(spec.Options?.GetValueOrDefault("BlueStock", "-1") ?? "-1");
        selectedAmberStock = int.Parse(spec.Options?.GetValueOrDefault("AmberStock", "-1") ?? "-1");
        this.smokeImage = smokeImage;
        graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = 1024,
            PreferredBackBufferHeight = 700
        };
        IsMouseVisible = true;
        Window.Title = "Oasis Reversi | 古典リバーシ";
    }

    protected override void LoadContent()
    {
        batch = new SpriteBatch(GraphicsDevice);
        pixel = new Texture2D(GraphicsDevice, 1, 1);
        pixel.SetData(new[] { Color.White });
        const int discSize = 512;
        disc = new Texture2D(GraphicsDevice, discSize, discSize);
        var colors = new Color[discSize * discSize];
        float center = (discSize - 1) / 2f;
        for (int y = 0; y < discSize; y++)
        for (int x = 0; x < discSize; x++)
        {
            float radius = MathF.Sqrt((x - center) * (x - center) + (y - center) * (y - center));
            colors[y * discSize + x] = Color.White * Math.Clamp(center - radius, 0, 1);
        }
        disc.SetData(colors);
        slab = CreateEboniteSlab();
        NewGame();
    }

    /// <summary>赤褐色の硬質ゴム板をイメージした独自の模様。</summary>
    private Texture2D CreateEboniteSlab()
    {
        const int size = 512;
        var texture = new Texture2D(GraphicsDevice, size, size);
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float flow = MathF.Sin(x * 0.037f + y * 0.065f + 1.8f * MathF.Sin(y * 0.024f))
                + 0.65f * MathF.Sin(x * 0.018f - y * 0.05f);
            float vein = MathF.Pow(MathF.Abs(MathF.Sin(flow * 1.7f)), 6);
            pixels[y * size + x] = new Color((int)(112 - 22 * vein), (int)(61 - 14 * vein), (int)(57 - 12 * vein));
        }
        texture.SetData(pixels);
        return texture;
    }

    private void NewGame()
    {
        if (connecting is not null || thinking is not null || sending is not null) return;
        Position next;
        try { next = Position.Create(selectedWidth, selectedHeight, selectedBlueStock, selectedAmberStock); }
        catch (ArgumentOutOfRangeException) { configurationError = "持ち石の合計・範囲を確認してください"; return; }
        configurationError = "";
        if (engine is not null) engine.DisposeAsync().AsTask().GetAwaiter().GetResult();
        engine = null;
        position = next;
        transcript.Clear();
        started = DateTimeOffset.UtcNow;
        saved = false;
        status = "エンジン接続中";
        var options = new Dictionary<string, string>(spec.Options ?? new Dictionary<string, string>());
        options["BoardWidth"] = selectedWidth.ToString();
        options["BoardHeight"] = selectedHeight.ToString();
        options["BlueStock"] = selectedBlueStock.ToString();
        options["AmberStock"] = selectedAmberStock.ToString();
        connecting = EngineClient.Start(spec with { Options = options }, closing.Token);
    }

    protected override void Update(GameTime gameTime)
    {
        var mouse = Mouse.GetState();
        bool clicked = mouse.LeftButton == ButtonState.Pressed && previous.LeftButton == ButtonState.Released;
        previous = mouse;
        try
        {
            if (connecting is { IsCompleted: true } ready)
            {
                connecting = null;
                engine = ready.GetAwaiter().GetResult();
                status = "中央のマスに交互に置きます";
            }
            if (sending is { IsCompleted: true } sent)
            {
                sending = null;
                sent.GetAwaiter().GetResult();
            }
            if (thinking is { IsCompleted: true } calculated)
            {
                thinking = null;
                var reply = calculated.GetAwaiter().GetResult();
                AddMove(reply.Square, reply.Elapsed);
            }
            if (clicked)
            {
                configurationError = "";
                if (WidthMinus.Contains(mouse.Position)) selectedWidth = Math.Max(1, selectedWidth - 1);
                if (WidthPlus.Contains(mouse.Position)) selectedWidth = Math.Min(19, selectedWidth + 1);
                if (HeightMinus.Contains(mouse.Position)) selectedHeight = Math.Max(1, selectedHeight - 1);
                if (HeightPlus.Contains(mouse.Position)) selectedHeight = Math.Min(19, selectedHeight + 1);
                int area = selectedWidth * selectedHeight;
                if (BlueMinus.Contains(mouse.Position)) selectedBlueStock = StockStep(selectedBlueStock, -1, area);
                if (BluePlus.Contains(mouse.Position)) selectedBlueStock = StockStep(selectedBlueStock, 1, area);
                if (AmberMinus.Contains(mouse.Position)) selectedAmberStock = StockStep(selectedAmberStock, -1, area);
                if (AmberPlus.Contains(mouse.Position)) selectedAmberStock = StockStep(selectedAmberStock, 1, area);
                if (ResetButton.Contains(mouse.Position)) NewGame();
            }
            if (engine is not null && sending is null && thinking is null && connecting is null)
            {
                if (position.IsFinished)
                {
                    status = position.BlackCount == position.WhiteCount ? "引き分け" :
                        position.BlackCount > position.WhiteCount ? "青の勝ち" : "琥珀の勝ち";
                    if (!saved && smokeImage is null)
                    {
                        saved = true;
                        string directory = Path.Combine(Program.RecordRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N"));
                        Match.Save(directory, started, new("Human", "human", null, null, new Dictionary<string, string>()),
                            engine.Participant, transcript, position);
                    }
                }
                else if (position.Turn == Disc.White)
                {
                    status = "琥珀が思考中";
                    thinking = Think(engine);
                }
                else
                {
                    status = position.IsOpening ? "青：中央の空きマスを選ぶ" : "青：着手可能なマスを選ぶ";
                    var legal = position.LegalMoves();
                    if (smokeImage is not null && transcript.Count < 6) HumanMove(legal[0]);
                    else if (legal.Count == 1 && legal[0] == -1) HumanMove(-1);
                    else if (clicked && mouse.X >= Left && mouse.X < Left + Cell * position.Width && mouse.Y >= Top && mouse.Y < Top + Cell * position.Height)
                    {
                        int square = ((mouse.Y - Top) / Cell) * position.Width + (mouse.X - Left) / Cell;
                        if (legal.Contains(square)) HumanMove(square);
                    }
                }
            }
        }
        catch (Exception error)
        {
            status = "接続または棋譜保存に失敗";
            Console.Error.WriteLine(error.Message);
            if (engine is not null) { engine.DisposeAsync().AsTask().GetAwaiter().GetResult(); engine = null; }
        }
        base.Update(gameTime);
    }

    private void HumanMove(int square)
    {
        AddMove(square, 0);
        sending = engine!.Command("play black " + Match.Move(square, position), closing.Token);
    }

    private void AddMove(int square, double milliseconds)
    {
        string color = Match.Color(position.Turn);
        position = position.Play(square);
        transcript.Add(new(transcript.Count + 1, color, Match.Move(square, position), milliseconds));
    }

    private async Task<(int, double)> Think(EngineClient client)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        int move = Position.ParseCoordinate(await client.Command("genmove white", closing.Token), position.Width, position.Height);
        return (move, watch.Elapsed.TotalMilliseconds);
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(new Color(30, 23, 27));
        batch.Begin();
        Fill(new(Left - 4, Top - 4, Cell * position.Width + 8, Cell * position.Height + 8), new Color(178, 131, 87));
        batch.Draw(slab, new Rectangle(Left, Top, Cell * position.Width, Cell * position.Height), Color.White);
        var legal = position.IsFinished || position.Turn != Disc.Black ? new List<int>() : position.LegalMoves();
        for (int i = 0; i < position.Area; i++)
        {
            int x = Left + i % position.Width * Cell, y = Top + i / position.Width * Cell;
            Fill(new(x, y, Cell, 1), new Color(185, 145, 103));
            Fill(new(x, y, 1, Cell), new Color(185, 145, 103));
            if (position.At(i) is { } color)
            {
                batch.Draw(disc, StoneRect(x + 1, y + 3, .78f), new Color(14, 13, 15, 150));
                batch.Draw(disc, StoneRect(x, y, .78f), color == Disc.Black ? new Color(138, 179, 233) : new Color(131, 76, 30));
                batch.Draw(disc, StoneRect(x, y, .72f), color == Disc.Black ? new Color(47, 102, 184) : new Color(240, 176, 70));
            }
            else if (legal.Contains(i)) batch.Draw(disc, StoneRect(x, y, .20f), new Color(243, 225, 194));
        }
        if (transcript.Count > 0 && transcript[^1].Square != "pass")
        {
            int i = Position.ParseCoordinate(transcript[^1].Square, position.Width, position.Height);
            int x = Left + i % position.Width * Cell, y = Top + i / position.Width * Cell;
            batch.Draw(disc, StoneRect(x, y, .13f), position.At(i) == Disc.Black ? Color.White : new Color(87, 45, 26));
        }
        int labelSize = Math.Clamp(Cell / 3, 10, 21);
        for (int i = 0; i < position.Width; i++)
            Text(((char)('A' + i)).ToString(), Left + i * Cell + Cell / 2 - labelSize / 3, Top - labelSize - 9, labelSize, Color.White);
        for (int i = 0; i < position.Height; i++)
            Text((i + 1).ToString(), Left - labelSize * 2 - 5, Top + i * Cell + Cell / 2 - labelSize / 2, labelSize, Color.White);
        Text("CLASSICAL REVERSI", 670, 75, 29, new Color(227, 181, 106));
        Text("きふわらべ エボナイト", 670, 122, 23, Color.White);
        Fill(new(670, 171, 310, 1), new Color(130, 96, 83));
        Text("青  あなた", 670, 192, 25, Color.White);
        Text(position.BlackCount.ToString(), 915, 192, 30, Color.White);
        Text("持ち石 " + StockText(position.BlueRemaining), 670, 225, 17, Color.White);
        Text("琥珀  エボナイト", 670, 258, 25, Color.White);
        Text(position.WhiteCount.ToString(), 915, 258, 30, Color.White);
        Text("持ち石 " + StockText(position.AmberRemaining), 670, 291, 17, Color.White);
        Text($"手数 {transcript.Count}", 670, 317, 17, Color.White);
        DrawSize(WidthMinus, WidthPlus, selectedWidth, "横幅");
        DrawSize(HeightMinus, HeightPlus, selectedHeight, "縦幅");
        DrawSize(BlueMinus, BluePlus, selectedBlueStock, "青の持ち石");
        DrawSize(AmberMinus, AmberPlus, selectedAmberStock, "琥珀の持ち石");
        Text(configurationError, 670, 514, 16, new Color(255, 170, 130));
        Text(status, 670, 552, 18, new Color(236, 193, 122));
        Fill(ResetButton, new Color(91, 60, 59));
        Text("新しい対局", 760, 605, 22, Color.White);
        batch.End();
        if (smokeImage is not null && (transcript.Count >= 6 || position.IsFinished) && thinking is null && sending is null)
        {
            var backBuffer = GraphicsDevice.PresentationParameters;
            int width = backBuffer.BackBufferWidth, height = backBuffer.BackBufferHeight;
            var data = new Color[width * height];
            GraphicsDevice.GetBackBufferData(data);
            using var capture = new Texture2D(GraphicsDevice, width, height);
            capture.SetData(data);
            using var file = File.Create(smokeImage);
            capture.SaveAsPng(file, width, height);
            Exit();
        }
        base.Draw(gameTime);
    }

    private Rectangle StoneRect(int x, int y, float fraction)
    {
        int size = Math.Max(2, (int)(Cell * fraction));
        return new Rectangle(x + (Cell - size) / 2, y + (Cell - size) / 2, size, size);
    }

    private static string StockText(int quantity) => quantity == -1 ? "∞" : quantity.ToString();

    private static int StockStep(int quantity, int delta, int area)
    {
        if (quantity == -1) return delta > 0 ? 1 : area;
        if (delta > 0 && quantity >= area || delta < 0 && quantity <= 1) return -1;
        return Math.Clamp(quantity + delta, 1, area);
    }

    private void DrawSize(Rectangle minus, Rectangle plus, int value, string label)
    {
        Fill(minus, new Color(91, 60, 59));
        Fill(plus, new Color(91, 60, 59));
        Text("−", minus.X + 13, minus.Y + 5, 19, Color.White);
        Text("＋", plus.X + 12, plus.Y + 5, 19, Color.White);
        Text(StockText(value), minus.Right + 12, minus.Y + 5, 19, Color.White);
        Text(label, plus.Right + 13, plus.Y + 5, 19, Color.White);
    }

    private void Fill(Rectangle rectangle, Color color) => batch.Draw(pixel, rectangle, color);

    private void Text(string text, int x, int y, int size, Color color)
    {
        if (!labels.TryGetValue((text, size), out var texture))
        {
            using var font = new System.Drawing.Font("Yu Gothic UI", size, System.Drawing.GraphicsUnit.Pixel);
            using var measure = new System.Drawing.Bitmap(1, 1);
            using var context = System.Drawing.Graphics.FromImage(measure);
            var extent = context.MeasureString(text, font);
            using var bitmap = new System.Drawing.Bitmap((int)Math.Ceiling(extent.Width) + 2, (int)Math.Ceiling(extent.Height) + 2);
            using var canvas = System.Drawing.Graphics.FromImage(bitmap);
            canvas.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            canvas.DrawString(text, font, System.Drawing.Brushes.White, 0, 0);
            using var stream = new MemoryStream();
            bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
            stream.Position = 0;
            labels[(text, size)] = texture = Texture2D.FromStream(GraphicsDevice, stream);
        }
        batch.Draw(texture, new Vector2(x, y), color);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            closing.Cancel();
            try
            {
                if (connecting is { } task) engine = task.GetAwaiter().GetResult();
                sending?.GetAwaiter().GetResult();
                thinking?.GetAwaiter().GetResult();
            }
            catch (Exception error) when (error is OperationCanceledException or InvalidOperationException or IOException) { }
            if (engine is not null) engine.DisposeAsync().AsTask().GetAwaiter().GetResult();
            closing.Dispose();
            foreach (var label in labels.Values) label.Dispose();
            slab?.Dispose();
            disc?.Dispose();
            pixel?.Dispose();
            batch?.Dispose();
        }
        base.Dispose(disposing);
    }
}
