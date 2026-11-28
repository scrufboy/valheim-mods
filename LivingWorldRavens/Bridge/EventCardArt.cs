extern alias GameDrawing;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using GameDrawing::System.Drawing;
using GameDrawing::System.Drawing.Drawing2D;
using GameDrawing::System.Drawing.Imaging;
using GameDrawing::System.Drawing.Text;

namespace LwcRavens;

internal static class EventCardArt
{
    private const int Width = 1100;
    private const int HeaderHeight = 170;
    private const int SpeechWidth = 710;
    private static readonly Regex Speaker = new(@"^\*\*(Hugin|Munin)\*\* · (.*?)(?<style>\*\*|__|\*|)“(.+)”\k<style>$", RegexOptions.CultureInvariant);
    private static readonly Regex MarkdownEscape = new(@"\\([\\*_~\x60|>\[\]<])", RegexOptions.CultureInvariant);
    private static readonly Regex Sentence = new(@"(?<=[.!?…])\s+(?=\S)", RegexOptions.CultureInvariant);

    public static byte[]? Render(RaidCards.Card card, byte[] eventArt, string portraits, string? exchange)
    {
        var remarks = new List<(bool Hugin, string Icon, string Text, string Portrait, string Style)>(2);
        if (exchange != null)
        {
            foreach (string line in exchange.Split('\n'))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var match = Speaker.Match(line.Trim());
                if (!match.Success) return null;
                bool hugin = match.Groups[1].Value == "Hugin";
                if (remarks.Exists(remark => remark.Hugin == hugin)) return null;
                string text = MarkdownEscape.Replace(match.Groups[3].Value, "$1").Replace("\u200b", "");
                string reaction = match.Groups[2].Value.Trim();
                string file = RavenPortraits.ForReaction(portraits, hugin, reaction) ?? Path.Combine(portraits, Portrait(card, hugin));
                var fileInfo = new FileInfo(file);
                if (text.Length == 0 || !fileInfo.Exists || fileInfo.Length is <= 0 or > 2 * 1024 * 1024) return null;
                remarks.Add((hugin, reaction, text, file, match.Groups["style"].Value));
            }
            if (remarks.Count == 0) return null;
        }

        using var heading = new Font("Segoe UI", 39, FontStyle.Bold, GraphicsUnit.Pixel);
        using var label = new Font("Segoe UI", 17, FontStyle.Bold, GraphicsUnit.Pixel);
        using var emoji = new Font("Segoe UI Emoji", 21, FontStyle.Regular, GraphicsUnit.Pixel);
        using var realm = new Font("Segoe UI", 18, FontStyle.Regular, GraphicsUnit.Pixel);
        using var prose = new Font("Segoe UI", 22, FontStyle.Regular, GraphicsUnit.Pixel);
        using var asides = new Font("Segoe UI", 22, FontStyle.Italic, GraphicsUnit.Pixel);
        using var emphasis = new Font("Segoe UI", 23, FontStyle.Bold, GraphicsUnit.Pixel);
        using var underline = new Font("Segoe UI", 23, FontStyle.Underline, GraphicsUnit.Pixel);
        using var left = new StringFormat { Alignment = StringAlignment.Near };
        using var right = new StringFormat { Alignment = StringAlignment.Far };
        var rows = new List<(string Setup, string Emphasis, float SetupHeight, float EmphasisHeight, int Height)>(2);
        using (var measurement = new Bitmap(1, 1))
        using (var metrics = Graphics.FromImage(measurement))
        {
            foreach (var remark in remarks)
            {
                var parts = Sentence.Split(remark.Text, 2);
                string setup = parts.Length == 2 ? parts[0] : "";
                string bold = parts.Length == 2 ? parts[1] : parts[0];
                var format = remark.Hugin ? left : right;
                float setupHeight = setup.Length == 0 ? 0 : metrics.MeasureString(setup, remark.Hugin ? prose : asides, SpeechWidth, format).Height;
                var accentFont = remark.Style switch { "__" => underline, "*" => asides, "**" => emphasis, _ => prose };
                float boldHeight = metrics.MeasureString(bold, accentFont, SpeechWidth, format).Height;
                rows.Add((setup, bold, setupHeight, boldHeight, Math.Max(140, (int)Math.Ceiling(72 + setupHeight + boldHeight))));
            }
        }

        int height = HeaderHeight + (rows.Count == 0 ? 0 : 24 + 22 * (rows.Count - 1) + 22);
        foreach (var row in rows) height += row.Height;
        using var canvas = new Bitmap(Width, height, PixelFormat.Format24bppRgb);
        using var graphics = Graphics.FromImage(canvas);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        graphics.Clear(Rgb(0x23252C));
        var (first, second, accent) = Palette(card);
        var header = new Rectangle(0, 0, Width, HeaderHeight);
        using (var grade = new LinearGradientBrush(header, Rgb(first), Rgb(second), 0f))
            graphics.FillRectangle(grade, header);
        int titleX = card.Death ? 145 : 42;
        int titleWidth = card.Death ? 895 : 820;
        string phase = card.Death ? card.Phase.Replace(Voice.DeathMarker, "").TrimStart() : card.Phase;
        if (card.Death) DrawIcon(graphics, Voice.DeathMarker, emoji, accent, titleX, 26);
        int phaseInset = card.Death ? 33 : 0;
        DrawText(graphics, phase, label, accent, new RectangleF(titleX + phaseInset, 30, titleWidth - phaseInset, 26), left);
        var titleArea = new RectangleF(titleX - 2, 57, titleWidth, 55);
        if (graphics.MeasureString(card.Heading, heading).Width > titleWidth)
        {
            using var smaller = new Font("Segoe UI", 27, FontStyle.Bold, GraphicsUnit.Pixel);
            DrawText(graphics, card.Heading, smaller, 0xFAFAFC, titleArea, left);
        }
        else DrawText(graphics, card.Heading, heading, 0xFAFAFC, titleArea, left);
        DrawText(graphics, card.Realm, realm, 0xD2D6DD, new RectangleF(titleX, 119, titleWidth, 32), left);
        using (var stream = new MemoryStream(eventArt, false))
        using (var art = Image.FromStream(stream))
        {
            if (card.BossDefeat) DrawSlainArt(graphics, art, accent);
            else DrawArt(graphics, art, card.Death ? new Rectangle(51, 22, 58, 126) : new Rectangle(879, 7, 171, 159));
        }

        int y = HeaderHeight + 24;
        for (int index = 0; index < remarks.Count; index++)
        {
            var remark = remarks[index];
            var row = rows[index];
            bool hugin = remark.Hugin;
            int bubbleX = hugin ? 199 : 90;
            int textX = bubbleX + 23;
            int tailY = y + (hugin ? 58 : 62);
            DrawBubble(graphics, new Rectangle(bubbleX, y + 10, 766, row.Height - 19),
                hugin, hugin ? 176 : 885, tailY, hugin ? 0x263039 : 0x2D2838, hugin ? 0x506873 : 0x69607E);
            using (var portrait = Image.FromFile(remark.Portrait))
                DrawArt(graphics, portrait, new Rectangle(hugin ? 31 : 890, y, 150, 140));
            var format = hugin ? left : right;
            string speaker = hugin ? "Hugin" : "Munin";
            int speakerColor = hugin ? 0x9EE1EB : 0xDCCAF9;
            DrawText(graphics, speaker, label, speakerColor, new RectangleF(textX, y + 24, SpeechWidth, 27), format);
            if (remark.Icon.Length != 0)
            {
                float nameWidth = graphics.MeasureString(speaker, label).Width;
                float iconX = hugin ? textX + nameWidth + 4 : textX + SpeechWidth - nameWidth - 26;
                DrawIcon(graphics, remark.Icon, emoji, speakerColor, iconX, y + 21);
            }
            float textY = y + 54;
            if (row.SetupHeight > 0)
            {
                DrawText(graphics, row.Setup, hugin ? prose : asides, 0xE7E5EC,
                    new RectangleF(textX, textY, SpeechWidth, row.SetupHeight + 2), format);
                textY += row.SetupHeight;
            }
            var accentFont = remark.Style switch { "__" => underline, "*" => asides, "**" => emphasis, _ => prose };
            DrawText(graphics, row.Emphasis, accentFont, 0xFCFBFF,
                new RectangleF(textX, textY, SpeechWidth, row.EmphasisHeight + 3), format);
            y += row.Height + 22;
        }

        using var band = new SolidBrush(Rgb(card.Color));
        graphics.FillRectangle(band, 0, 0, 8, height);
        using var png = new MemoryStream();
        canvas.Save(png, ImageFormat.Png);
        return png.ToArray();
    }

    private static string Portrait(RaidCards.Card card, bool hugin)
    {
        if (card.Death) return hugin ? "hugin_thoughtful.png" : "munin_solemn_3.png";
        if (card.Subject == "army_moder") return hugin ? "hugin_watchful.png" : "munin_grim.png";
        return hugin ? card.Subject == "bats" ? "hugin_alarmed.png" : "hugin_warning.png" : "munin_smirking_2.png";
    }

    private static (int Left, int Right, int Accent) Palette(RaidCards.Card card) =>
        card.BossDefeat ? (0x564025, 0x302720, 0xF1D28F) :
        card.Death ? (0x422C37, 0x242832, 0xE6ADB4) : card.Subject switch
    {
        "foresttrolls" => (0x354B37, 0x1B2B29, 0xA6C48D),
        "bats" => (0x4B355B, 0x272038, 0xC9A6E5),
        "army_moder" => (0x2F506B, 0x1C293D, 0xA3D9F3),
        "army_bonemass" => (0x3E4931, 0x212B29, 0xC7CC89),
        "army_theelder" => (0x444936, 0x2A2923, 0xD1B786),
        "army_eikthyr" => (0x414B35, 0x2F3325, 0xD8D3A7),
        "wolves" => (0x333C53, 0x222834, 0xBDCBDD),
        "skeletons" => (0x4C433E, 0x302829, 0xDCC7B1),
        "surtlings" => (0x563A2D, 0x312627, 0xFFBC83),
        "blobs" => (0x3C5036, 0x242D2A, 0xB3CE7C),
        "ghosts" => (0x354A51, 0x262C39, 0xB1D9E0),
        "army_goblin" => (0x55482B, 0x362D26, 0xE4C887),
        "army_seekers" => (0x3B465B, 0x292336, 0xC6BDEB),
        "army_gjall" => (0x583C34, 0x39272D, 0xE8AB82),
        "army_charred" or "army_charredspawners" => (0x503330, 0x36262B, 0xF29A86),
        "army_jotuns" => (0x34445C, 0x272C41, 0xAFC5EF),
        "army_elakingar" => (0x3A5048, 0x28383A, 0xA6D3BB),
        "hildirboss1" => (0x584233, 0x322529, 0xECB986),
        "hildirboss2" => (0x393B59, 0x242842, 0xC1C6F0),
        "hildirboss3" => (0x51473A, 0x302C31, 0xD7BB94),
        _ => (0x383B45, 0x252934, 0xC1C7D2)
    };

    private static Color Rgb(int color) => Color.FromArgb(255, (color >> 16) & 255, (color >> 8) & 255, color & 255);

    private static void DrawText(Graphics graphics, string value, Font font, int color, RectangleF bounds, StringFormat format)
    {
        using var brush = new SolidBrush(Rgb(color));
        graphics.DrawString(value, font, brush, bounds, format);
    }

    private static void DrawIcon(Graphics graphics, string value, Font font, int color, float x, float y)
    {
        using var brush = new SolidBrush(Rgb(color));
        graphics.DrawString(value.Replace("\uFE0F", ""), font, brush, new PointF(x, y));
    }

    private static void DrawArt(Graphics graphics, Image image, Rectangle bounds)
    {
        float scale = Math.Min((float)bounds.Width / image.Width, (float)bounds.Height / image.Height);
        float w = image.Width * scale, h = image.Height * scale;
        graphics.DrawImage(image, bounds.X + (bounds.Width - w) / 2, bounds.Y + (bounds.Height - h) / 2, w, h);
    }

    private static void DrawSlainArt(Graphics graphics, Image art, int accent)
    {
        var medallion = new Rectangle(886, 12, 146, 146);
        using var fill = new SolidBrush(Rgb(0x302720));
        using var ring = new Pen(Rgb(0x916A3E), 2.5f);
        using var gold = new Pen(Rgb(accent), 1.5f);
        graphics.FillEllipse(fill, medallion);
        graphics.DrawEllipse(ring, medallion);
        graphics.DrawArc(gold, medallion, 197, 95);
        graphics.DrawArc(gold, medallion, 18, 75);
        DrawArt(graphics, art, new Rectangle(895, 18, 127, 130));

        // Two pieces of a broken blade mark the end of the encounter.
        var seal = new Rectangle(998, 107, 49, 49);
        using var emblem = new SolidBrush(Rgb(accent));
        graphics.FillEllipse(fill, seal);
        graphics.DrawEllipse(gold, seal);
        graphics.FillPolygon(emblem, new[] { new Point(1009, 117), new Point(1019, 121), new Point(1027, 129),
            new Point(1021, 131), new Point(1013, 125) });
        graphics.FillPolygon(emblem, new[] { new Point(1027, 131), new Point(1035, 140), new Point(1032, 143),
            new Point(1024, 135), new Point(1028, 135) });
        graphics.DrawLine(gold, 1029, 145, 1037, 137);
    }

    private static void DrawBubble(Graphics graphics, Rectangle bounds, bool left, int tipX, int tipY, int fill, int outline)
    {
        const int radius = 28;
        int x = bounds.X, y = bounds.Y, r = bounds.Right, b = bounds.Bottom;
        using var path = new GraphicsPath();
        path.AddArc(x, y, radius, radius, 180, 90);
        path.AddArc(r - radius, y, radius, radius, 270, 90);
        if (!left) path.AddLines(new[] { new Point(r, tipY - 12), new Point(tipX, tipY), new Point(r, tipY + 12) });
        path.AddArc(r - radius, b - radius, radius, radius, 0, 90);
        path.AddArc(x, b - radius, radius, radius, 90, 90);
        if (left) path.AddLines(new[] { new Point(x, tipY + 12), new Point(tipX, tipY), new Point(x, tipY - 12) });
        path.CloseFigure();
        using var brush = new SolidBrush(Rgb(fill));
        using var pen = new Pen(Rgb(outline), 1.2f);
        graphics.FillPath(brush, path);
        graphics.DrawPath(pen, path);
    }
}
