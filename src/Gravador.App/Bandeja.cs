using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Gravador.Nucleo;

namespace Gravador.App;

internal sealed class Bandeja : IDisposable
{
    private readonly NotifyIcon _icone = new() { Visible = false };
    private Icon? _atual;

    public Bandeja(Action abrir, Action configurar, Action sair)
    {
        var menu = new ContextMenuStrip { ShowImageMargin = false };
        menu.Items.Add("Abrir", null, (_, _) => abrir());
        menu.Items.Add("Configurações", null, (_, _) => configurar());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Sair", null, (_, _) => sair());
        _icone.ContextMenuStrip = menu;
        _icone.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) abrir(); };
        Mostrar(EstadoGravador.Esperando);
        _icone.Visible = true;
    }

    /// <param name="estado">Nulo enquanto o programa fecha.</param>
    public void Mostrar(EstadoGravador? estado)
    {
        var (cor, texto) = estado switch
        {
            EstadoGravador.Gravando => (Color.FromArgb(226, 61, 61), "Gravador: gravando"),
            EstadoGravador.Pausado => (Color.FromArgb(226, 160, 40), "Gravador: em pausa"),
            EstadoGravador.Encerrando => (Color.FromArgb(226, 160, 40), "Gravador: reunião encerrada, finalizando"),
            EstadoGravador.Esperando => (Color.FromArgb(150, 150, 150), "Gravador"),
            _ => (Color.FromArgb(150, 150, 150), "Gravador: salvando para sair"),
        };
        if (_icone.Text == texto) return;
        var anterior = _atual;
        _icone.Icon = _atual = Desenhar(cor);
        _icone.Text = texto;
        if (anterior is not null) Soltar(anterior);
    }

    public void Balao(string texto) => _icone.ShowBalloonTip(5000, "Gravador", texto, ToolTipIcon.Info);

    private static Icon Desenhar(Color cor)
    {
        using var imagem = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(imagem))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var pincel = new SolidBrush(cor);
            using var caneta = new Pen(cor, 3);
            g.DrawEllipse(caneta, 3, 3, 25, 25);
            g.FillEllipse(pincel, 9, 9, 13, 13);
        }
        return Icon.FromHandle(imagem.GetHicon());
    }

    private static void Soltar(Icon icone)
    {
        DestroyIcon(icone.Handle);
        icone.Dispose();
    }

    public void Dispose()
    {
        _icone.Visible = false;
        _icone.ContextMenuStrip?.Dispose();
        _icone.Dispose();
        if (_atual is not null) Soltar(_atual);
    }

    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icone);
}
