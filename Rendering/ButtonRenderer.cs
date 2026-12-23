using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using OpenWigi.Sdk;

namespace OpenWigiDash.MSTeams.Rendering;

/// <summary>
/// O que um botão mostra. Mesmo desenho dos botões do plugin do Discord (ícone do sistema, rótulo, símbolo da
/// marca grande no canto), nas cores do Teams.
/// </summary>
public sealed record ButtonVisual(string Glyph, string Label)
{
    /// <summary>Cor de fundo do estado (vermelho mudo, verde atender). <c>null</c> = roxo do Teams.</summary>
    public Color? Accent { get; init; }

    /// <summary>Segunda linha, menor (ex.: nome da reunião).</summary>
    public string? Detail { get; init; }

    /// <summary>Desenha apagado (Teams fechado, sem reunião).</summary>
    public bool Dimmed { get; init; }

    /// <summary>Barra no rodapé, de 0 a 1 (retorno do toque). <c>null</c> = sem barra.</summary>
    public double? Level { get; init; }

    /// <summary>Contador no canto superior direito (ex.: avisos não lidos).</summary>
    public int? Badge { get; init; }

    /// <summary>Ícone pequeno no canto inferior direito do principal (ex.: a mão do "segure").</summary>
    public string? GlyphBadge { get; init; }

    /// <summary>Anel em volta do <see cref="GlyphBadge"/>, quase fechado: "segure" (long press).</summary>
    public bool BadgeHold { get; init; }

    /// <summary>Risco diagonal sobre o ícone (câmera desligada = a mesma câmera, cortada).</summary>
    public bool Slashed { get; init; }

    /// <summary>Emoji do Teams (Fluent Emoji) no lugar do ícone: like, heart, applause, laugh, surprised, hand.</summary>
    public string? Emoji { get; init; }

    /// <summary>Lista (ex.: últimos avisos), desenhada no lugar do ícone quando o tile é alto (Large).</summary>
    public IReadOnlyList<ListLine>? Lines { get; init; }

    /// <summary>
    /// Pessoa no lugar do ícone: bolinha com as iniciais na cor da pessoa (a foto não vem pela UI Automation).
    /// </summary>
    public string? Avatar { get; init; }
}

/// <summary>Uma linha da lista: título em destaque, texto menor embaixo e, se houver, a bolinha da pessoa.</summary>
public sealed record ListLine(string Title, string? Body, string? Avatar = null);

/// <summary>
/// Desenha os tiles na área de conteúdo do widget (o host pinta a moldura e o canto arredondado). Os tamanhos vão do
/// Mini (98x70 menos a moldura) ao Large.
/// </summary>
public static class ButtonRenderer
{
    /// <summary>Roxo do Teams (brand do novo Teams, #5B5FC7).</summary>
    public static readonly Color TeamsPurple = Color.FromArgb(91, 95, 199);

    /// <summary>Vermelho do Teams (sair, recusar, microfone mudo).</summary>
    public static readonly Color Danger = Color.FromArgb(196, 49, 75);

    /// <summary>Verde de atender.</summary>
    public static readonly Color Success = Color.FromArgb(35, 140, 80);

    /// <summary>Âmbar da mão levantada.</summary>
    public static readonly Color Raised = Color.FromArgb(196, 124, 14);

    private static readonly string IconFont = PickIconFont();

    public static WidgetFrame Render(PixelSize size, WidgetTheme theme, ButtonVisual visual)
    {
        using var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            // Fundo do estado e, por cima, o símbolo do Teams num tom mais escuro da mesma cor (como no Discord).
            var background = visual.Accent ?? TeamsPurple;
            var logo = Blend(background, Color.Black, 0.16);
            var foreground = ToColor(theme.PrimaryForeground);
            if (visual.Dimmed)
            {
                background = Blend(background, Color.Black, 0.5);
                logo = Blend(logo, Color.Black, 0.5);
                foreground = Blend(foreground, background, 0.5);
            }
            g.Clear(background);
            DrawLogo(g, size, logo);

            // Mini (meia célula): só ícone e rótulo curto, sem a segunda linha.
            var compact = size.Height < 100;
            var hasDetail = !compact && !string.IsNullOrEmpty(visual.Detail);
            var labelHeight = compact ? Math.Max(12, size.Height / 5) : Math.Clamp(size.Height / 7, 16, 24);
            var textBlock = labelHeight + (hasDetail ? labelHeight * 4 / 5 : 0) + (compact ? (visual.Level is null ? 4 : 9) : 8);
            var top = compact ? 3 : 6;
            var iconArea = new RectangleF(0, top, size.Width, size.Height - textBlock - top);
            var tall = size.Height >= 220;

            if (visual.Lines is { Count: > 0 } lines && tall)
            {
                var reserved = visual.Badge is null ? 0 : BadgeHeight(size) + 6;
                DrawLines(g, theme, new RectangleF(12, top + 4 + reserved, size.Width - 24, size.Height - textBlock - top - 8 - reserved), lines,
                    background, foreground);
            }
            else
            {
                var glyphSize = compact ? Math.Min(iconArea.Height * 1.05f, size.Width * 0.45f) : Math.Min(iconArea.Height * 0.62f, size.Width * 0.4f);
                if (visual.Avatar is { } person)
                {
                    var d = Math.Min(iconArea.Height * (compact ? 0.95f : 0.8f), size.Width * 0.45f);
                    var center = new PointF(iconArea.X + iconArea.Width / 2, iconArea.Y + iconArea.Height / 2);
                    DrawAvatar(g, new RectangleF(center.X - d / 2, center.Y - d / 2, d, d), person, visual.Dimmed);
                    glyphSize = d * 0.8f;
                }
                else if (visual.Emoji is { } emoji && EmojiImages.Get(emoji) is { } image)
                {
                    // O emoji é colorido e "cheio": um pouco maior que o glifo para pesar igual.
                    var side = Math.Min(iconArea.Height * (compact ? 1.0f : 0.78f), size.Width * 0.5f);
                    var rect = new RectangleF(iconArea.X + (iconArea.Width - side) / 2, iconArea.Y + (iconArea.Height - side) / 2, side, side);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    using var attributes = new ImageAttributes();
                    if (visual.Dimmed)
                        attributes.SetColorMatrix(new ColorMatrix { Matrix33 = 0.4f });
                    lock (image)
                        g.DrawImage(image, Rectangle.Round(rect), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attributes);
                }
                else
                {
                    using var brush = new SolidBrush(foreground);
                    var box = new IconRect(iconArea.X, iconArea.Y, iconArea.Width, iconArea.Height);
                    var place = WidgetIconLayout.Place(false, box, glyphSize * GlyphFill);
                    DrawGlyph(g, visual.Glyph, new PointF(place.Main.CenterX, place.Main.CenterY), place.MainSize, brush);
                }
                if (visual.Slashed)
                    DrawSlash(g, iconArea, glyphSize, background, foreground);
                if (visual.GlyphBadge is { } badgeGlyph)
                    DrawGlyphBadge(g, iconArea, glyphSize, badgeGlyph, background, foreground, visual.BadgeHold);
            }

            if (visual.Badge is { } badge and > 0)
                DrawBadge(g, size, theme, badge, background, foreground);

            var y = size.Height - textBlock;
            using (var labelFont = new Font(theme.SecondaryFontFamily, labelHeight * 0.8f, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(foreground))
                g.DrawString(visual.Label, labelFont, brush, new RectangleF(4, y, size.Width - 8, labelHeight + 2), Centered);

            if (hasDetail)
            {
                using var detailFont = new Font(theme.PrimaryFontFamily, labelHeight * 0.65f, GraphicsUnit.Pixel);
                using var brush = new SolidBrush(Blend(foreground, background, 0.25));
                g.DrawString(visual.Detail!, detailFont, brush, new RectangleF(4, y + labelHeight, size.Width - 8, labelHeight), Centered);
            }

            if (visual.Level is { } level)
            {
                // Longe dos cantos: o host corta o canto arredondado do conteúdo.
                const int inset = 10;
                var track = new RectangleF(inset, size.Height - 6, size.Width - inset * 2, compact ? 3 : 4);
                using var trackBrush = new SolidBrush(Blend(background, foreground, 0.2));
                using var fillBrush = new SolidBrush(foreground);
                g.FillRectangle(trackBrush, track);
                g.FillRectangle(fillBrush, track with { Width = (float)(track.Width * Math.Clamp(level, 0, 1)) });
            }
        }
        return ToFrame(bitmap);
    }

    /// <summary>
    /// Chamada tocando: quem liga em cima e os dois botões embaixo, atender (verde) à esquerda e recusar
    /// (vermelho) à direita, cada um ocupando a metade do tile que o toque usa. <paramref name="pulse"/> clareia
    /// o fundo (o tile pisca enquanto toca).
    /// </summary>
    public static WidgetFrame RenderCall(PixelSize size, WidgetTheme theme, string caller, bool withVideo, bool pulse, string? account = null)
    {
        using var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var background = pulse ? Lighter(TeamsPurple) : TeamsPurple;
            var foreground = ToColor(theme.PrimaryForeground);
            g.Clear(background);
            DrawLogo(g, size, Blend(background, Color.Black, 0.16));

            var compact = size.Height < 100;
            var nameHeight = compact ? Math.Max(13, size.Height / 5) : Math.Clamp(size.Height / 6, 18, 28);
            var subHeight = compact ? 0 : nameHeight * 0.7f;
            var top = compact ? 4f : 10f;
            // Bolinha da pessoa à esquerda do nome, o conjunto centralizado.
            var d = compact ? nameHeight : nameHeight + subHeight;
            var gap = d * 0.3f;
            using var nameFont = new Font(theme.SecondaryFontFamily, nameHeight * 0.8f, GraphicsUnit.Pixel);
            using var subFont = new Font(theme.PrimaryFontFamily, Math.Max(1, subHeight * 0.8f), GraphicsUnit.Pixel);
            var calling = string.IsNullOrEmpty(account) ? "está ligando" : $"está ligando · {account}";
            var textWidth = Math.Max(g.MeasureString(caller, nameFont).Width, compact ? 0 : g.MeasureString(calling, subFont).Width);
            var maxText = size.Width - 16 - d - gap;
            textWidth = Math.Min(textWidth, maxText);
            var x0 = (size.Width - (d + gap + textWidth)) / 2;
            DrawAvatar(g, new RectangleF(x0, top, d, d), caller, false, ring: background);
            using var leftAligned = new StringFormat(Centered) { Alignment = StringAlignment.Near };
            var textX = x0 + d + gap;
            using (var brush = new SolidBrush(foreground))
                g.DrawString(caller, nameFont, brush, new RectangleF(textX, top, textWidth + 4, compact ? d + 1 : nameHeight + 2), leftAligned);
            if (!compact)
            {
                using var brush = new SolidBrush(Blend(foreground, background, 0.25));
                g.DrawString(calling, subFont, brush, new RectangleF(textX, top + nameHeight, textWidth + 4, subHeight + 2), leftAligned);
            }

            var buttonsTop = top + nameHeight + subHeight + (compact ? 3 : 8);
            var margin = compact ? 5f : 10f;
            var between = compact ? 6f : 10f;
            var height = Math.Max(16, size.Height - buttonsTop - margin);
            var width = (size.Width - margin * 2 - between) / 2;
            DrawCallButton(g, theme, new RectangleF(margin, buttonsTop, width, height), withVideo ? Glyphs.Video : Glyphs.Phone, "Atender",
                Success, foreground);
            DrawCallButton(g, theme, new RectangleF(margin + width + between, buttonsTop, width, height), Glyphs.HangUp, "Recusar",
                Danger, foreground);
        }
        return ToFrame(bitmap);
    }

    /// <summary>
    /// Chamada em andamento: a bolinha da pessoa (ou o ícone de pessoas, numa reunião), o nome, há quanto tempo e
    /// o estado do microfone e da câmera. Wide: bolinha à esquerda e texto à direita; Small: um embaixo do outro.
    /// </summary>
    public static WidgetFrame RenderInCall(PixelSize size, WidgetTheme theme, string name, bool isMeeting, TimeSpan elapsed,
        bool? micOn, bool? cameraOn, string? account = null)
    {
        using var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var background = TeamsPurple;
            var foreground = ToColor(theme.PrimaryForeground);
            g.Clear(background);
            DrawLogo(g, size, Blend(background, Color.Black, 0.16));

            var wide = size.Width >= size.Height * 1.8f;
            var time = elapsed.TotalHours >= 1 ? elapsed.ToString(@"h\:mm\:ss") : elapsed.ToString(@"mm\:ss");
            var status = $"{(isMeeting ? "Em reunião" : "Em chamada")} · {time}";
            var nameHeight = Math.Clamp(size.Height / 6.5f, 15, 26);
            using var nameFont = new Font(theme.SecondaryFontFamily, nameHeight * 0.8f, GraphicsUnit.Pixel);
            using var statusFont = new Font(theme.PrimaryFontFamily, nameHeight * 0.6f, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(foreground);
            using var dim = new SolidBrush(Blend(foreground, background, 0.25));
            var pill = Math.Clamp(size.Height * 0.2f, 18, 30);

            RectangleF avatar;
            RectangleF text;
            StringFormat format;
            if (wide)
            {
                var d = size.Height * 0.62f;
                avatar = new RectangleF(size.Height * 0.2f, (size.Height - d) / 2, d, d);
                var x = avatar.Right + size.Height * 0.16f;
                text = new RectangleF(x, avatar.Y + d * 0.02f, size.Width - x - 12, d);
                format = new StringFormat(Centered) { Alignment = StringAlignment.Near };
            }
            else
            {
                var d = size.Height * 0.4f;
                avatar = new RectangleF((size.Width - d) / 2, size.Height * 0.07f, d, d);
                text = new RectangleF(6, avatar.Bottom + 4, size.Width - 12, size.Height - avatar.Bottom - 6);
                format = Centered;
            }

            if (isMeeting)
            {
                using (var fill = new SolidBrush(Blend(background, Color.Black, 0.3)))
                    g.FillEllipse(fill, avatar);
                DrawGlyph(g, Glyphs.People, new PointF(avatar.X + avatar.Width / 2, avatar.Y + avatar.Height / 2), avatar.Width * 0.5f, brush);
            }
            else
                DrawAvatar(g, avatar, name, false, ring: background);

            // Nome, tempo e, no Wide, os dois estados em pílulas embaixo.
            var lineY = text.Y;
            g.DrawString(name, nameFont, brush, new RectangleF(text.X, lineY, text.Width, nameHeight + 2), format);
            lineY += nameHeight + 1;
            g.DrawString(status, statusFont, dim, new RectangleF(text.X, lineY, text.Width, nameHeight * 0.8f), format);
            lineY += nameHeight * 0.8f;
            if (!string.IsNullOrEmpty(account))
            {
                g.DrawString(account, statusFont, dim, new RectangleF(text.X, lineY, text.Width, nameHeight * 0.8f), format);
                lineY += nameHeight * 0.8f;
            }
            lineY += wide ? 6 : 3;
            if (lineY + pill <= size.Height - 2)
            {
                var states = new[]
                {
                    (micOn == false ? Glyphs.MicrophoneOff : Glyphs.Microphone, micOn == false, false),
                    (Glyphs.Video, cameraOn != true, cameraOn != true),
                };
                var width = pill * 1.6f;
                var gap = pill * 0.35f;
                var x = wide ? text.X : (size.Width - (width * 2 + gap)) / 2;
                foreach (var (glyph, off, slashed) in states)
                {
                    var rect = new RectangleF(x, lineY, width, pill);
                    var color = off && glyph == Glyphs.MicrophoneOff ? Danger : Blend(background, Color.Black, 0.3);
                    using (var path = RoundedRect(Rectangle.Round(rect), (int)(pill / 2)))
                    using (var fill = new SolidBrush(color))
                        g.FillPath(fill, path);
                    var area = new RectangleF(rect.X, rect.Y + 1, rect.Width, rect.Height - 2);
                    DrawGlyph(g, glyph, new PointF(area.X + area.Width / 2, area.Y + area.Height / 2), pill * 0.55f, brush);
                    if (slashed)
                        DrawSlash(g, area, pill * 0.5f, color, foreground);
                    x += width + gap;
                }
            }
        }
        return ToFrame(bitmap);
    }

    /// <summary>Pílula com ícone e, se couber, o texto ao lado.</summary>
    private static void DrawCallButton(Graphics g, WidgetTheme theme, RectangleF rect, string glyph, string text, Color color, Color foreground)
    {
        using (var path = RoundedRect(Rectangle.Round(rect), (int)Math.Min(rect.Height / 2, 18)))
        using (var fill = new SolidBrush(color))
            g.FillPath(fill, path);
        using var brush = new SolidBrush(foreground);
        var glyphSide = Math.Min(rect.Height * 0.5f, 30);
        using var font = new Font(theme.SecondaryFontFamily, Math.Clamp(rect.Height * 0.3f, 11, 18), GraphicsUnit.Pixel);
        var textWidth = g.MeasureString(text, font).Width;
        var withText = rect.Width >= glyphSide + textWidth + 26;
        var total = withText ? glyphSide + 6 + textWidth : glyphSide;
        var x = rect.X + (rect.Width - total) / 2;
        DrawGlyph(g, glyph, new PointF(x + glyphSide / 2, rect.Y + rect.Height / 2), glyphSide, brush);
        if (withText)
        {
            using var left = new StringFormat(Centered) { Alignment = StringAlignment.Near };
            g.DrawString(text, font, brush, new RectangleF(x + glyphSide + 6, rect.Y, textWidth + 4, rect.Height), left);
        }
    }

    /// <summary>Lista de títulos e textos, de cima para baixo, até onde couber.</summary>
    private static void DrawLines(Graphics g, WidgetTheme theme, RectangleF area, IReadOnlyList<ListLine> lines, Color background, Color foreground)
    {
        using var titleFont = new Font(theme.SecondaryFontFamily, 15, GraphicsUnit.Pixel);
        using var bodyFont = new Font(theme.PrimaryFontFamily, 13, GraphicsUnit.Pixel);
        using var titleBrush = new SolidBrush(foreground);
        using var bodyBrush = new SolidBrush(Blend(foreground, background, 0.3));
        using var divider = new Pen(Blend(background, foreground, 0.2));
        using var left = new StringFormat(Centered) { Alignment = StringAlignment.Near };
        const float lineHeight = 40;
        var y = area.Y;
        foreach (var line in lines)
        {
            if (y + lineHeight > area.Bottom + 1)
                break;
            if (y > area.Y)
                g.DrawLine(divider, area.X, y - 3, area.Right, y - 3);
            var x = area.X;
            if (line.Avatar is { } person)
            {
                DrawAvatar(g, new RectangleF(x, y + 3, 32, 32), person, false);
                x += 42;
            }
            g.DrawString(line.Title, titleFont, titleBrush, new RectangleF(x, y, area.Right - x, 19), left);
            if (!string.IsNullOrEmpty(line.Body))
                g.DrawString(line.Body, bodyFont, bodyBrush, new RectangleF(x, y + 19, area.Right - x, 17), left);
            y += lineHeight + 6;
        }
    }

    /// <summary>Cores das bolinhas de pessoa, parecidas com as do Teams.</summary>
    private static readonly Color[] AvatarPalette =
    [
        Color.FromArgb(0, 120, 212), Color.FromArgb(202, 80, 16), Color.FromArgb(0, 128, 116), Color.FromArgb(135, 100, 184),
        Color.FromArgb(196, 49, 75), Color.FromArgb(73, 130, 5), Color.FromArgb(194, 57, 179), Color.FromArgb(3, 131, 135),
    ];

    /// <summary>
    /// Iniciais do nome: primeira letra do primeiro e do último nome ("Pedro Dias" vira "PD"), só uma se o nome é
    /// uma palavra.
    /// </summary>
    public static string Initials(string name)
    {
        var words = name.Split([' ', '.', '_', '-', '(', ')'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => char.IsLetter(w[0])).ToList();
        if (words.Count == 0)
            return "?";
        var first = char.ToUpperInvariant(words[0][0]).ToString();
        return words.Count == 1 ? first : first + char.ToUpperInvariant(words[^1][0]);
    }

    /// <summary>Cor da pessoa, sempre a mesma para o mesmo nome (hash próprio: o de string muda a cada execução).</summary>
    public static Color AvatarColor(string name)
    {
        uint hash = 2166136261;
        foreach (var c in name.Trim().ToLowerInvariant())
            hash = (hash ^ c) * 16777619;
        return AvatarPalette[hash % (uint)AvatarPalette.Length];
    }

    /// <summary>Bolinha com as iniciais na cor da pessoa; <paramref name="ring"/> desenha a borda da cor do fundo.</summary>
    internal static void DrawAvatar(Graphics g, RectangleF rect, string name, bool dimmed, Color? ring = null)
    {
        if (ring is { } border)
        {
            using var ringBrush = new SolidBrush(border);
            g.FillEllipse(ringBrush, RectangleF.Inflate(rect, 2, 2));
        }
        var color = AvatarColor(name);
        if (dimmed)
            color = Blend(color, Color.Black, 0.5);
        using (var fill = new SolidBrush(color))
            g.FillEllipse(fill, rect);
        using var font = new Font("Segoe UI Semibold", rect.Height * 0.4f, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(dimmed ? Color.FromArgb(160, 160, 160) : Color.White);
        g.DrawString(Initials(name), font, brush, rect, Centered);
    }

    /// <summary>Ícone pequeno num círculo da cor do fundo, encostado no canto inferior direito do principal.</summary>
    private static void DrawGlyphBadge(Graphics g, RectangleF area, float glyphSize, string glyph, Color background, Color foreground, bool hold)
    {
        var d = glyphSize * 0.62f;
        var cx = area.X + area.Width / 2 + glyphSize * 0.55f;
        var cy = area.Y + area.Height / 2 + glyphSize * 0.36f;
        var circle = new RectangleF(cx - d / 2, cy - d / 2, d, d);
        using (var fill = new SolidBrush(background))
            g.FillEllipse(fill, RectangleF.Inflate(circle, 2, 2));
        using var brush = new SolidBrush(foreground);
        DrawGlyph(g, glyph, new PointF(cx, cy), d * (hold ? 0.6f : 0.72f), brush);
        if (hold)
        {
            // Anel de "segure", como o progresso do long press: quase fechado, aberto em cima.
            using var ring = new Pen(foreground, Math.Max(1.5f, d / 14)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawArc(ring, RectangleF.Inflate(circle, -d * 0.04f, -d * 0.04f), -60, 300);
        }
    }

    /// <summary>Risco do canto superior esquerdo ao inferior direito, com contorno da cor do fundo.</summary>
    private static void DrawSlash(Graphics g, RectangleF area, float glyphSize, Color background, Color foreground)
    {
        var cx = area.X + area.Width / 2;
        var cy = area.Y + area.Height / 2;
        var half = glyphSize * 0.55f;
        var width = Math.Max(3f, glyphSize / 12);
        using (var gap = new Pen(background, width * 3) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLine(gap, cx - half, cy - half, cx + half, cy + half);
        using var line = new Pen(foreground, width) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(line, cx - half, cy - half, cx + half, cy + half);
    }

    private static readonly Lazy<Bitmap> LogoMask = new(LoadLogoMask);

    /// <summary>
    /// Símbolo do Teams (branco sobre preto, 512 px) como máscara: o brilho vira transparência, para pintar em
    /// qualquer cor. Desenho do logo: gilbarbara/logos (CC0).
    /// </summary>
    private static Bitmap LoadLogoMask()
    {
        using var stream = typeof(ButtonRenderer).Assembly.GetManifestResourceStream("OpenWigiDash.MSTeams.Rendering.teams-logo-mask.png")!;
        using var source = new Bitmap(stream);
        var mask = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
        for (var y = 0; y < source.Height; y++)
            for (var x = 0; x < source.Width; x++)
                mask.SetPixel(x, y, Color.FromArgb(source.GetPixel(x, y).R, 255, 255, 255));
        return mask;
    }

    /// <summary>Símbolo grande no canto inferior direito, saindo do tile (como no Discord), na cor <paramref name="color"/>.</summary>
    internal static void DrawLogo(Graphics g, PixelSize size, Color color)
    {
        var side = size.Height * 1.25f;
        var rect = new RectangleF(size.Width - side * 0.64f, size.Height - side * 0.7f, side, side);
        var mask = LogoMask.Value;
        using var attributes = new ImageAttributes();
        attributes.SetColorMatrix(new ColorMatrix(
        [
            [0, 0, 0, 0, 0],
            [0, 0, 0, 0, 0],
            [0, 0, 0, 0, 0],
            [0, 0, 0, 1, 0],
            [color.R / 255f, color.G / 255f, color.B / 255f, 0, 1],
        ]));
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        lock (mask)
            g.DrawImage(mask, Rectangle.Round(rect), 0, 0, mask.Width, mask.Height, GraphicsUnit.Pixel, attributes);
    }

    private static float BadgeHeight(PixelSize size) => size.Height < 100 ? 16f : Math.Clamp(size.Height / 6.5f, 20f, 26f);

    /// <summary>Contador vermelho no canto superior direito, como o de não lidos do Teams.</summary>
    private static void DrawBadge(Graphics g, PixelSize size, WidgetTheme theme, int count, Color background, Color foreground)
    {
        var height = BadgeHeight(size);
        using var font = new Font(theme.SecondaryFontFamily, height * 0.62f, GraphicsUnit.Pixel);
        var text = count > 9 ? "9+" : count.ToString();
        var textWidth = g.MeasureString(text, font).Width;
        var width = Math.Max(height, textWidth + height * 0.45f);
        var inset = size.Height < 100 ? 5f : 8f;
        var rect = new RectangleF(size.Width - width - inset, inset, width, height);
        using (var ring = new SolidBrush(background))
            g.FillEllipse(ring, RectangleF.Inflate(rect with { Width = height, X = rect.Right - height }, 2, 2));
        using (var path = RoundedRect(Rectangle.Round(rect), (int)(height / 2)))
        using (var fill = new SolidBrush(Danger))
            g.FillPath(fill, path);
        using var brush = new SolidBrush(foreground);
        g.DrawString(text, font, brush, rect, Centered);
    }

    internal static readonly StringFormat Centered = new()
    {
        Alignment = StringAlignment.Center,
        LineAlignment = StringAlignment.Center,
        Trimming = StringTrimming.EllipsisCharacter,
        FormatFlags = StringFormatFlags.NoWrap,
    };

    internal static WidgetFrame ToFrame(Bitmap bitmap)
    {
        var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var pixels = new byte[data.Stride * bitmap.Height];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            return new WidgetFrame(new PixelSize(bitmap.Width, bitmap.Height), FramePixelFormat.Bgra32, pixels, data.Stride);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    internal static GraphicsPath RoundedRect(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        var d = Math.Clamp(radius * 2, 0, Math.Min(r.Width, r.Height));
        if (d == 0)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d - 1, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d - 1, r.Bottom - d - 1, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d - 1, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>A cor um pouco mais clara (pulso de atenção).</summary>
    public static Color Lighter(Color color) => Blend(color, Color.White, 0.18);

    internal static Color ToColor(WidgetColor c) => Color.FromArgb(c.R, c.G, c.B);

    internal static Color Blend(Color a, Color b, double t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    /// <summary>Quanto do tamanho da fonte o desenho do glifo ocupa (a caixa da fonte tem sobra em volta).</summary>
    private const float GlyphFill = 0.8f;

    /// <summary>
    /// Desenha o glifo pelo contorno real, centrado em <paramref name="center"/> e com o maior lado igual a
    /// <paramref name="side"/> (a caixa da fonte não é centrada no desenho).
    /// </summary>
    internal static void DrawGlyph(Graphics g, string glyph, PointF center, float side, Brush brush)
    {
        using var family = new FontFamily(IconFont);
        using var path = new GraphicsPath();
        path.AddString(glyph, family, (int)FontStyle.Regular, 100, PointF.Empty, StringFormat.GenericTypographic);
        var bounds = path.GetBounds();
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;
        var scale = side / Math.Max(bounds.Width, bounds.Height);
        using var matrix = new Matrix();
        matrix.Translate(center.X, center.Y);
        matrix.Scale(scale, scale);
        matrix.Translate(-(bounds.X + bounds.Width / 2), -(bounds.Y + bounds.Height / 2));
        path.Transform(matrix);
        g.FillPath(brush, path);
    }

    private static string PickIconFont()
    {
        using var fonts = new InstalledFontCollection();
        return fonts.Families.Any(f => f.Name == "Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
    }
}

/// <summary>Emojis do Teams (Fluent Emoji 3D da Microsoft, MIT), embutidos no plugin.</summary>
internal static class EmojiImages
{
    private static readonly Dictionary<string, Bitmap?> Cache = [];

    public static Bitmap? Get(string name)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(name, out var image))
                return image;
            using var stream = typeof(EmojiImages).Assembly.GetManifestResourceStream($"OpenWigiDash.MSTeams.Rendering.Emoji.{name}.png");
            if (stream is null)
                image = null;
            else
            {
                // O GDI+ lê do stream enquanto o Bitmap existe: copia para soltar o stream.
                using var source = new Bitmap(stream);
                image = new Bitmap(source);
            }
            Cache[name] = image;
            return image;
        }
    }
}
