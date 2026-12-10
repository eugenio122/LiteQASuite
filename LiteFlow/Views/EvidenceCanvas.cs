using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LiteFlow.Editing;
using LiteFlow.Models;

namespace LiteFlow.Views;

/// <summary>
/// A superfície de desenho do centro da tela: mostra a evidência selecionada e é
/// onde as anotações são feitas.
///
/// <b>Desenha a imagem e as anotações no mesmo <c>OnRender</c>, e não um
/// <c>Image</c> com uma camada por cima.</b> Esse é o ponto do desenho: se a
/// imagem fosse esticada pelo WPF e a camada se posicionasse por conta própria,
/// existiriam duas contas de "onde a imagem está na tela" — e elas divergiriam no
/// primeiro redimensionamento de janela, pondo a seta a alguns pixels do campo que
/// ela aponta. Com uma conta só, a conversão de clique para pixel da imagem é exata
/// por construção.
///
/// <b>É um <see cref="FrameworkElement"/> cru</b>, não um <c>Canvas</c> com formas:
/// um rabisco de caneta são centenas de pontos redesenhados a cada movimento do
/// mouse, e um objeto visual por traço faria o WPF manter uma árvore que só cresce
/// enquanto se anota. É a mesma escolha do <c>AnnotationHost</c> do LiteShot.
///
/// <b>Os atalhos do editor moram aqui, e não na tela.</b> Ctrl+Z na
/// <c>UserControl</c> roubaria o desfazer de todos os campos de texto da tela —
/// exatamente o remendo que o LiteFlow 1.x carregava, conferindo na mão quem estava
/// com o foco. Aqui eles só valem quando a superfície tem o foco, que é quando você
/// acabou de clicar nela.
/// </summary>
public sealed class EvidenceCanvas : FrameworkElement
{
    /// <summary>Lado do quadradinho da alça, em pixels de tela.</summary>
    private const double HandleSize = 8;

    /// <summary>Folga do acerto do mouse, em pixels de tela.</summary>
    private const double HitTolerance = 6;

    public static readonly DependencyProperty ImageProperty = DependencyProperty.Register(
        nameof(Image),
        typeof(BitmapSource),
        typeof(EvidenceCanvas),
        new FrameworkPropertyMetadata(
            null,
            FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure,
            OnImageChanged));

    public static readonly DependencyProperty EditorProperty = DependencyProperty.Register(
        nameof(Editor),
        typeof(AnnotationEditor),
        typeof(EvidenceCanvas),
        new FrameworkPropertyMetadata(null, OnEditorChanged));

    private readonly TextBox _textBox;

    private Annotation? _textTarget;
    private bool _isClosingText;
    private bool _isReleasingCapture;

    private double _scale = 1;
    private Point _origin;
    private Rect _textBoxRect = new(0, 0, 0, 0);
    private Point _textBoxOrigin;

    public EvidenceCanvas()
    {
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;

        // A evidência costuma ser exibida reduzida; sem isto o print sai com
        // serrilhado e o texto fotografado fica ilegível.
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

        _textBox = new TextBox
        {
            Visibility = Visibility.Collapsed,

            // Aceita quebra de linha, e não quebra sozinha por largura: a anotação
            // sai exatamente como foi digitada. Um texto que se rearranjasse
            // conforme a caixa sairia de cima do campo que ele explica.
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,

            MinWidth = 60,
            Padding = new Thickness(2, 0, 2, 0),
            BorderThickness = new Thickness(1)
        };

        _textBox.KeyDown += OnTextBoxKeyDown;
        _textBox.TextChanged += OnTextBoxTextChanged;
        _textBox.LostKeyboardFocus += OnTextBoxLostKeyboardFocus;

        AddVisualChild(_textBox);
        AddLogicalChild(_textBox);
    }

    /// <summary>A evidência selecionada, em tamanho real.</summary>
    public BitmapSource? Image
    {
        get => (BitmapSource?)GetValue(ImageProperty);
        set => SetValue(ImageProperty, value);
    }

    /// <summary>O editor que guarda as anotações, a seleção e o histórico.</summary>
    public AnnotationEditor? Editor
    {
        get => (AnnotationEditor?)GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    // ------------------------------------------------- caixa de texto embutida

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) =>
        index == 0 ? _textBox : throw new ArgumentOutOfRangeException(nameof(index));

    protected override Size MeasureOverride(Size availableSize)
    {
        _textBox.Measure(availableSize);

        // Dentro de um Grid o espaço vem finito. Infinito só acontece se alguém
        // puser isto num ScrollViewer: aí o tamanho da imagem é a melhor resposta.
        var width = double.IsInfinity(availableSize.Width) ? Image?.PixelWidth ?? 0 : availableSize.Width;
        var height = double.IsInfinity(availableSize.Height) ? Image?.PixelHeight ?? 0 : availableSize.Height;

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _textBox.Arrange(_textBoxRect);
        return finalSize;
    }

    // ----------------------------------------------------------- repintura

    /// <summary>
    /// A conta única: quanto a imagem está reduzida e onde ela começa na tela.
    /// Recalculada na repintura e também em cada evento de mouse — ela é barata, e
    /// depender da ordem entre repintura e clique seria pedir para errar por um
    /// quadro depois de um redimensionamento.
    /// </summary>
    private bool TryComputeLayout(out Rect imageRect)
    {
        imageRect = new Rect(0, 0, 0, 0);

        var image = Image;
        if (image is null || image.PixelWidth <= 0 || image.PixelHeight <= 0) return false;

        var available = RenderSize;
        if (available.Width <= 0 || available.Height <= 0) return false;

        // Nunca amplia além de 100%: um print pequeno esticado na tela cheia só
        // mostra pixel grande, e a anotação ficaria grossa no arquivo.
        _scale = Math.Min(
            Math.Min(available.Width / image.PixelWidth, available.Height / image.PixelHeight),
            1.0);

        var width = image.PixelWidth * _scale;
        var height = image.PixelHeight * _scale;

        _origin = new Point((available.Width - width) / 2, (available.Height - height) / 2);
        imageRect = new Rect(_origin, new Size(width, height));

        var editor = Editor;
        if (editor is not null) editor.ViewScale = _scale;

        return true;
    }

    private Point ToImage(Point screen) => new(
        (screen.X - _origin.X) / Math.Max(_scale, 1e-6),
        (screen.Y - _origin.Y) / Math.Max(_scale, 1e-6));

    private Point ToScreen(Point image) => new(
        image.X * _scale + _origin.X,
        image.Y * _scale + _origin.Y);

    private double ImageTolerance => HitTolerance / Math.Max(_scale, 1e-6);

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var image = Image;
        if (image is null || !TryComputeLayout(out var imageRect)) return;

        drawingContext.DrawImage(image, imageRect);

        var editor = Editor;
        if (editor is null) return;

        drawingContext.PushClip(new RectangleGeometry(imageRect));
        drawingContext.PushTransform(new MatrixTransform(_scale, 0, 0, _scale, _origin.X, _origin.Y));

        AnnotationRenderer.DrawAll(drawingContext, editor.Items, editor.InProgress);

        drawingContext.Pop();
        drawingContext.Pop();

        // A moldura, as alças e a faixa do corte são desenhadas fora da
        // transformação, em pixels de tela: uma alça tem que ter oito pixels
        // agarráveis esteja a imagem a 100% ou a 20%.
        DrawSelection(drawingContext, editor);
        DrawCrop(drawingContext, editor, imageRect);
    }

    private void DrawSelection(DrawingContext drawingContext, AnnotationEditor editor)
    {
        var selected = editor.Selected;
        if (selected is null) return;

        var bounds = AnnotationGeometry.Bounds(selected);
        if (bounds.IsEmpty) return;

        var rect = new Rect(ToScreen(bounds.TopLeft), ToScreen(bounds.BottomRight));
        rect.Inflate(3, 3);
        if (rect.IsEmpty) return;

        drawingContext.DrawRectangle(null, DashedPen(), rect);

        var border = SolidPen();

        foreach (var handle in AnnotationGeometry.HandlesFor(selected))
        {
            var center = ToScreen(AnnotationGeometry.HandlePosition(selected, handle));

            drawingContext.DrawRectangle(
                Brushes.White,
                border,
                new Rect(center.X - HandleSize / 2, center.Y - HandleSize / 2, HandleSize, HandleSize));
        }
    }

    private void DrawCrop(DrawingContext drawingContext, AnnotationEditor editor, Rect imageRect)
    {
        if (editor.CropRect is not { } crop) return;

        var rect = new Rect(ToScreen(crop.TopLeft), ToScreen(crop.BottomRight));

        // Escurece o que vai embora, em vez de só contornar o que fica: é a leitura
        // imediata de "isto é o que sobra".
        var shade = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0));
        shade.Freeze();

        drawingContext.DrawGeometry(
            shade,
            null,
            new CombinedGeometry(
                GeometryCombineMode.Exclude,
                new RectangleGeometry(imageRect),
                new RectangleGeometry(rect)));

        drawingContext.DrawRectangle(null, DashedPen(), rect);
    }

    /// <summary>
    /// A cor da casca, quando ela existe. A moldura de seleção faz parte do tema
    /// como qualquer outra coisa da tela — e um azul fixo brigaria com o tema claro.
    /// </summary>
    private Brush AccentBrush => TryFindResource("Brush.Accent") as Brush ?? Brushes.DodgerBlue;

    private Pen DashedPen()
    {
        var pen = new Pen(AccentBrush, 1) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) };
        pen.Freeze();
        return pen;
    }

    private Pen SolidPen()
    {
        var pen = new Pen(AccentBrush, 1);
        pen.Freeze();
        return pen;
    }

    // --------------------------------------------------------------- mouse

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);

        var editor = Editor;
        if (editor is null || !editor.HasStep) return;

        // Clicar dentro da caixa de texto é posicionar o cursor, não desenhar. O
        // TextBox marca o evento como tratado e ele não chegaria até aqui, mas
        // depender disso é depender de um detalhe de outro controle.
        if (_textBox.IsVisible && _textBox.IsMouseOver) return;

        if (!TryComputeLayout(out var imageRect)) return;

        var position = e.GetPosition(this);

        // Tirar o foco da caixa de texto já confirma o que foi digitado; a chamada
        // explícita é a rede para o caso de o foco não se mover.
        Focus();
        CloseTextEditing(commit: true);

        // Clique na moldura cinza em volta da imagem não é clique na imagem.
        if (!imageRect.Contains(position)) return;

        CaptureMouse();
        editor.PointerDown(ToImage(position), e.ClickCount, ImageTolerance);

        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        var editor = Editor;
        if (editor is null) return;
        if (!TryComputeLayout(out _)) return;

        var point = ToImage(e.GetPosition(this));

        if (IsMouseCaptured)
        {
            editor.PointerMove(point);
            return;
        }

        Cursor = ResolveCursor(editor, point);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);

        if (!IsMouseCaptured) return;

        // O gesto é fechado ANTES de soltar a captura. Soltar primeiro dispararia
        // OnLostMouseCapture, que cancela o gesto — e todo traço desenhado seria
        // descartado no instante em que o botão subisse.
        var editor = Editor;

        if (editor is not null && TryComputeLayout(out _))
            editor.PointerUp(ToImage(e.GetPosition(this)));

        _isReleasingCapture = true;

        try
        {
            ReleaseMouseCapture();
        }
        finally
        {
            _isReleasingCapture = false;
        }

        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);

        // Perder a captura no meio de um arrasto — um Alt+Tab, um diálogo que
        // aparece — não pode deixar um traço meio feito preso na tela. A soltura
        // normal, no fim do gesto, passa por aqui com a bandeira levantada.
        if (_isReleasingCapture) return;

        Editor?.CancelGesture();
    }

    private Cursor ResolveCursor(AnnotationEditor editor, Point point)
    {
        if (!editor.HasStep) return Cursors.Arrow;
        if (editor.Tool != EditorTool.Select) return Cursors.Cross;

        var tolerance = ImageTolerance;

        return editor.HandleUnder(point, tolerance) switch
        {
            EditorHandle.TopLeft or EditorHandle.BottomRight => Cursors.SizeNWSE,
            EditorHandle.TopRight or EditorHandle.BottomLeft => Cursors.SizeNESW,
            EditorHandle.Start or EditorHandle.End => Cursors.SizeAll,
            _ => editor.IsOverAnnotation(point, tolerance) ? Cursors.SizeAll : Cursors.Arrow
        };
    }

    // ------------------------------------------------------------- teclado

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        var editor = Editor;
        if (editor is null || !editor.HasStep) return;

        // Com a caixa de texto aberta, Delete e Backspace são do texto. Ela trata
        // e marca a tecla como usada, mas o evento é roteado e chegaria aqui de
        // qualquer forma se algum dia deixasse de marcar.
        if (_textTarget is not null) return;

        // Ctrl+Z e Ctrl+Y não são tratados aqui: eles são ApplicationCommands.Undo
        // e .Redo, declarados na tela, e desfazem a última coisa feita no cenário —
        // um traço, um corte ou a exclusão de uma evidência. Tratá-los aqui faria o
        // desfazer depender de onde está o foco, que é justamente o que a linha do
        // tempo única veio evitar.

        if (e.Key is Key.Delete or Key.Back)
        {
            editor.DeleteSelected();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            editor.CancelGesture();
            e.Handled = true;
        }
    }

    // ---------------------------------------------------------- ferramenta Texto

    private void OnTextEditRequested(Annotation annotation, bool isNew)
    {
        if (!TryComputeLayout(out _)) return;
        if (AnnotationGeometry.PointCount(annotation) == 0) return;

        _textTarget = annotation;

        var anchor = ToScreen(AnnotationGeometry.Get(annotation, 0));

        // O corpo da fonte está em pixels da imagem; na tela ele vale o mesmo que o
        // texto desenhado valerá, para você digitar no tamanho em que vai ficar.
        var fontSize = Math.Max(8, annotation.FontSize * _scale);

        _textBox.FontFamily = SafeFontFamily(annotation.FontFamily);
        _textBox.FontSize = fontSize;
        _textBox.FontWeight = FontWeights.SemiBold;
        _textBox.Text = annotation.Text ?? "";

        _textBoxOrigin = new Point(Math.Max(0, anchor.X - 3), Math.Max(0, anchor.Y - 3));
        ResizeTextBox();

        _textBox.Visibility = Visibility.Visible;
        InvalidateArrange();

        // O foco só pega depois de o controle ter sido posicionado nesta passada de
        // layout; pedir agora, direto, cairia num controle de tamanho zero.
        Dispatcher.BeginInvoke(
            new Action(() =>
            {
                if (_textTarget is null) return;

                _textBox.Focus();

                if (isNew) _textBox.CaretIndex = _textBox.Text.Length;
                else _textBox.SelectAll();
            }),
            DispatcherPriority.Input);
    }

    private void CloseTextEditing(bool commit)
    {
        if (_textTarget is null || _isClosingText) return;

        _isClosingText = true;

        try
        {
            var editor = Editor;
            var text = _textBox.Text;

            _textTarget = null;
            _textBox.Visibility = Visibility.Collapsed;
            _textBoxRect = new Rect(0, 0, 0, 0);
            InvalidateArrange();

            if (editor is null) return;

            if (commit) editor.CommitText(text);
            else editor.CancelText();
        }
        finally
        {
            _isClosingText = false;
        }
    }

    /// <summary>
    /// <b>Enter quebra a linha; Ctrl+Enter confirma.</b> Era o contrário antes de o
    /// texto virar multilinha — e a inversão é a certa: quem está digitando um
    /// parágrafo sobre um print aperta Enter esperando uma linha nova, não o fim da
    /// digitação. Clicar fora também confirma, e Esc continua cancelando.
    /// </summary>
    private void OnTextBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            CloseTextEditing(commit: true);
            Focus();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            CloseTextEditing(commit: false);
            Focus();
            e.Handled = true;
        }
    }

    private void OnTextBoxLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) =>
        CloseTextEditing(commit: true);

    private void OnTextBoxTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_textTarget is null) return;

        ResizeTextBox();
        InvalidateArrange();
    }

    /// <summary>
    /// A caixa cresce com o que está escrito: mais uma linha a cada Enter, mais
    /// larga conforme a linha mais comprida. Uma caixa de tamanho fixo esconderia
    /// o começo do que foi digitado, que é justamente o que se quer conferir antes
    /// de confirmar.
    /// </summary>
    private void ResizeTextBox()
    {
        var lineHeight = _textBox.FontSize * 1.45;
        var lines = Math.Max(1, _textBox.LineCount);

        // LineCount é -1 enquanto o controle não mediu; aí vale contar na string.
        if (_textBox.LineCount <= 0) lines = AnnotationRenderer.SplitLines(_textBox.Text).Length;

        var available = Math.Max(60, RenderSize.Width - _textBoxOrigin.X - 8);
        var width = Math.Max(90, Math.Min(380, available));

        var height = lines * lineHeight + 8;
        height = Math.Min(height, Math.Max(lineHeight + 8, RenderSize.Height - _textBoxOrigin.Y - 8));

        _textBoxRect = new Rect(_textBoxOrigin.X, _textBoxOrigin.Y, width, height);
    }

    private static FontFamily SafeFontFamily(string? name)
    {
        try
        {
            return string.IsNullOrWhiteSpace(name) ? SystemFonts.MessageFontFamily : new FontFamily(name);
        }
        catch (Exception)
        {
            return SystemFonts.MessageFontFamily;
        }
    }

    // ------------------------------------------------------ propriedades

    private static void OnImageChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var canvas = (EvidenceCanvas)sender;

        // Trocar de evidência no meio de uma digitação: o texto já não pertence a
        // esta imagem, então não vale.
        canvas.CloseTextEditing(commit: false);
    }

    private static void OnEditorChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var canvas = (EvidenceCanvas)sender;

        if (e.OldValue is AnnotationEditor previous)
        {
            previous.Changed -= canvas.OnEditorStateChanged;
            previous.TextEditRequested -= canvas.OnTextEditRequested;
        }

        if (e.NewValue is AnnotationEditor current)
        {
            current.Changed += canvas.OnEditorStateChanged;
            current.TextEditRequested += canvas.OnTextEditRequested;
        }

        canvas.InvalidateVisual();
    }

    private void OnEditorStateChanged() => InvalidateVisual();
}