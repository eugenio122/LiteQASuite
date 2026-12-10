using System;
using System.Collections.Generic;
using System.Windows;
using LiteFlow.Models;

namespace LiteFlow.Editing;

/// <summary>
/// O editor de anotação: o estado do gesto em curso, o que está selecionado, e o
/// histórico de desfazer. É o cérebro do editor, e <b>não conhece WPF visual
/// nenhum</b> — recebe pontos em pixels da imagem e mexe na lista de anotações da
/// evidência.
///
/// <b>Mexe na lista viva da evidência, não numa cópia.</b> É de propósito: o
/// autosave já grava sobre um <c>Clone()</c> do documento tirado na thread de
/// interface, então uma anotação confirmada aqui entra no próximo salvamento sem
/// ninguém precisar sincronizar nada. Uma lista paralela no editor seria uma
/// segunda verdade, e a pergunta "qual das duas o arquivo recebeu" não tem resposta
/// boa.
///
/// <b>O histórico não mora aqui.</b> Ele é do cenário inteiro
/// (<see cref="ScenarioHistory"/>), compartilhado com a linha do tempo de
/// evidências, para que o Ctrl+Z desfaça a última coisa feita — um traço, um corte
/// ou uma exclusão de print — em vez de depender de onde está o foco. O editor só
/// diz quando uma alteração começa, termina ou é abandonada.
///
/// <b>Espessura e corpo de fonte chegam em pixels de tela e são guardados em
/// pixels da imagem.</b> Essa conversão é a razão de o editor conhecer a escala de
/// exibição (<see cref="ViewScale"/>). Sem ela, "espessura 4" desenharia um fio de
/// cabelo num print 4K exibido a 30% e uma tarja num print pequeno: o número da
/// barra passaria a significar coisas diferentes conforme a imagem. Com ela, 4 é
/// sempre a grossura que você vê — e o traço gravado no relatório é proporcional ao
/// print, que é o que faz ele continuar legível depois de o Word reduzir a imagem.
/// </summary>
public sealed class AnnotationEditor
{
    private enum GestureMode
    {
        None,
        Drawing,
        Moving,
        Resizing,
        Cropping
    }

    private readonly ScenarioHistory _history;

    private EvidenceStep? _step;
    private EditorTool _tool = EditorTool.Select;

    public AnnotationEditor(ScenarioHistory history) => _history = history;

    private Annotation? _selected;
    private Annotation? _inProgress;
    private Annotation? _textTarget;
    private bool _textIsNew;

    private GestureMode _mode;
    private EditorHandle _activeHandle;
    private Point _lastPoint;
    private Point _gestureStart;
    private bool _moved;
    private Rect? _cropRect;

    // ------------------------------------------------------------------ eventos

    /// <summary>Algo mudou na tela. A superfície de desenho se repinta.</summary>
    public event Action? Changed;

    /// <summary>
    /// Algo mudou <b>para valer</b> — um gesto terminou. Separado de
    /// <see cref="Changed"/>, que dispara a cada pixel de arrasto: marcar o cenário
    /// como sujo e refazer a miniatura sessenta vezes por segundo seria um autosave
    /// reescrevendo o <c>.lflow</c> enquanto o traço está sendo feito.
    /// </summary>
    public event Action? Committed;

    /// <summary>
    /// A ferramenta Texto quer digitação. Quem atende é a superfície de desenho,
    /// que é a única que sabe onde, na tela, cai aquele ponto da imagem.
    /// O segundo argumento diz se o texto está nascendo agora.
    /// </summary>
    public event Action<Annotation, bool>? TextEditRequested;

    /// <summary>
    /// O usuário terminou de arrastar a área do corte. O retângulo vem em pixels da
    /// imagem, já aparado e inteiro. Quem corta de fato é o ViewModel — é ele que
    /// tem o cache e a imagem carregada.
    /// </summary>
    public event Action<Rect>? CropRequested;

    // ------------------------------------------------------------------ estado

    public bool HasStep => _step is not null;

    public int ImageWidth { get; private set; }

    public int ImageHeight { get; private set; }

    /// <summary>
    /// Pixels de tela por pixel de imagem. A superfície de desenho atualiza a cada
    /// repintura; o editor usa só para converter espessura e corpo de fonte.
    /// </summary>
    public double ViewScale { get; set; } = 1;

    public IReadOnlyList<Annotation> Items =>
        _step?.Annotations ?? (IReadOnlyList<Annotation>)Array.Empty<Annotation>();

    /// <summary>O traço que está sendo arrastado. Ainda não está na lista.</summary>
    public Annotation? InProgress => _inProgress;

    public Annotation? Selected => _selected;

    public bool HasSelection => _selected is not null;

    /// <summary>A área do corte enquanto está sendo arrastada, em pixels da imagem.</summary>
    public Rect? CropRect => _cropRect;

    /// <summary>A ferramenta ativa. Trocar abandona o gesto em curso.</summary>
    public EditorTool Tool
    {
        get => _tool;
        set
        {
            if (_tool == value) return;

            CancelGesture();
            _tool = value;

            // Sair da seta solta a seleção: as alças de uma anotação selecionada em
            // cima de uma tela onde você agora vai desenhar só atrapalham o alvo.
            if (_tool != EditorTool.Select) _selected = null;

            Changed?.Invoke();
        }
    }

    // ---------------------------------------------------- estilo vindo da barra

    /// <summary>Cor em <c>#AARRGGBB</c>, como está na barra de ferramentas.</summary>
    public string StrokeColor { get; set; } = "#FF3FB950";

    /// <summary>Espessura <b>em pixels de tela</b>, de 1 a 20, como na barra.</summary>
    public double StrokeThickness { get; set; } = 4;

    public string FontFamilyName { get; set; } = "Segoe UI";

    /// <summary>Corpo da fonte <b>em pixels de tela</b>, como na barra.</summary>
    public double FontSizeDip { get; set; } = 14;

    // ------------------------------------------------------------------ ligação

    /// <summary>
    /// Passa a editar outra evidência. Solta a seleção e o gesto em curso; o
    /// histórico <b>não</b> é zerado, porque ele é do cenário e não da evidência.
    /// </summary>
    public void Attach(EvidenceStep? step, int imageWidth, int imageHeight)
    {
        _step = step;
        ImageWidth = imageWidth;
        ImageHeight = imageHeight;

        _selected = null;
        _inProgress = null;
        _textTarget = null;
        _cropRect = null;
        _mode = GestureMode.None;
        _activeHandle = EditorHandle.None;

        Changed?.Invoke();
    }

    // -------------------------------------------------------------- consultas

    /// <summary>A alça da anotação selecionada sob o ponto — para o cursor do mouse.</summary>
    public EditorHandle HandleUnder(Point point, double tolerance) =>
        _selected is null ? EditorHandle.None : AnnotationGeometry.HandleAt(_selected, point, tolerance);

    /// <summary>Há alguma anotação sob o ponto — para o cursor do mouse.</summary>
    public bool IsOverAnnotation(Point point, double tolerance) => TopmostAt(point, tolerance) is not null;

    private Annotation? TopmostAt(Point point, double tolerance)
    {
        var items = Items;

        // De cima para baixo: a última desenhada é a que está na frente.
        for (var i = items.Count - 1; i >= 0; i--)
        {
            if (AnnotationGeometry.HitTest(items[i], point, tolerance)) return items[i];
        }

        return null;
    }

    // ----------------------------------------------------------------- mouse

    /// <param name="point">Onde o mouse desceu, em pixels da imagem.</param>
    /// <param name="clickCount">2 ou mais reabre a digitação de um texto.</param>
    /// <param name="tolerance">Folga do acerto, em pixels da imagem.</param>
    public void PointerDown(Point point, int clickCount, double tolerance)
    {
        if (_step is null) return;

        if (_tool == EditorTool.Crop)
        {
            _mode = GestureMode.Cropping;
            _gestureStart = point;
            _cropRect = new Rect(point, point);
            Changed?.Invoke();
            return;
        }

        if (_tool == EditorTool.Select)
        {
            PointerDownWithSelect(point, clickCount, tolerance);
            return;
        }

        if (_tool == EditorTool.Text)
        {
            var text = NewAnnotation(AnnotationKind.Text);
            AnnotationGeometry.Add(text, point);

            BeginChange();
            _inProgress = text;
            _textTarget = text;
            _textIsNew = true;

            Changed?.Invoke();
            TextEditRequested?.Invoke(text, true);
            return;
        }

        var annotation = NewAnnotation(ToKind(_tool));
        AnnotationGeometry.Add(annotation, point);

        // Linha, seta e forma nascem com os dois pontos no mesmo lugar: o segundo é
        // o que o arrasto vai empurrar.
        if (annotation.Kind is AnnotationKind.Line or AnnotationKind.Arrow or AnnotationKind.Shape)
            AnnotationGeometry.Add(annotation, point);

        BeginChange();
        _inProgress = annotation;
        _mode = GestureMode.Drawing;
        _gestureStart = point;
        _moved = false;

        Changed?.Invoke();
    }

    private void PointerDownWithSelect(Point point, int clickCount, double tolerance)
    {
        // A alça tem prioridade sobre o corpo: as duas se sobrepõem no canto, e
        // quem está mirando num quadradinho de oito pixels quer redimensionar.
        if (_selected is not null)
        {
            var handle = AnnotationGeometry.HandleAt(_selected, point, tolerance);

            if (handle != EditorHandle.None)
            {
                BeginChange();
                _mode = GestureMode.Resizing;
                _activeHandle = handle;
                _moved = false;
                return;
            }
        }

        var hit = TopmostAt(point, tolerance);

        if (hit is null)
        {
            if (_selected is null) return;

            _selected = null;
            Changed?.Invoke();
            return;
        }

        _selected = hit;

        if (clickCount >= 2 && hit.Kind == AnnotationKind.Text)
        {
            BeginChange();
            _textTarget = hit;
            _textIsNew = false;

            Changed?.Invoke();
            TextEditRequested?.Invoke(hit, false);
            return;
        }

        BeginChange();
        _mode = GestureMode.Moving;
        _lastPoint = point;
        _moved = false;

        Changed?.Invoke();
    }

    public void PointerMove(Point point)
    {
        switch (_mode)
        {
            case GestureMode.Drawing when _inProgress is not null:
                if (_inProgress.Kind is AnnotationKind.Pen or AnnotationKind.Highlight)
                    AnnotationGeometry.Add(_inProgress, point);
                else
                    AnnotationGeometry.Set(_inProgress, 1, point);

                _moved = true;
                Changed?.Invoke();
                break;

            case GestureMode.Moving when _selected is not null:
                AnnotationGeometry.Move(_selected, point - _lastPoint);
                _lastPoint = point;
                _moved = true;
                Changed?.Invoke();
                break;

            case GestureMode.Resizing when _selected is not null:
                AnnotationGeometry.DragHandle(_selected, _activeHandle, point);
                _moved = true;
                Changed?.Invoke();
                break;

            case GestureMode.Cropping:
                _cropRect = AnnotationGeometry.Normalize(_gestureStart, point);
                Changed?.Invoke();
                break;
        }
    }

    public void PointerUp(Point point)
    {
        switch (_mode)
        {
            case GestureMode.Drawing when _inProgress is not null:
                {
                    var annotation = _inProgress;

                    _inProgress = null;
                    _mode = GestureMode.None;

                    // Um clique sem arrasto não é uma linha de comprimento zero — é um
                    // clique errado. A caneta é a exceção: lá o clique é um pingo.
                    if (IsDegenerate(annotation))
                    {
                        CancelChange();
                        return;
                    }

                    _step!.Annotations.Add(annotation);
                    CommitChange();
                    return;
                }

            case GestureMode.Moving:
            case GestureMode.Resizing:
                {
                    _mode = GestureMode.None;
                    _activeHandle = EditorHandle.None;

                    // Clicar numa anotação só para selecioná-la não é uma alteração, e
                    // não deve empilhar um nível de desfazer nem sujar o cenário.
                    if (_moved) CommitChange();
                    else CancelChange();

                    return;
                }

            case GestureMode.Cropping:
                {
                    _mode = GestureMode.None;

                    var dragged = _cropRect ?? new Rect();
                    _cropRect = null;

                    if (dragged.Width < 4 || dragged.Height < 4 || ImageWidth <= 0 || ImageHeight <= 0)
                    {
                        Changed?.Invoke();
                        return;
                    }

                    // Aparar aqui, e não em quem corta: é o mesmo retângulo que vai
                    // deslocar as anotações, e um pixel de diferença entre os dois faria
                    // toda anotação do cenário escorregar a cada corte.
                    var rect = ImageCropper.Clamp(dragged, ImageWidth, ImageHeight);

                    BeginChange();
                    CropRequested?.Invoke(rect);
                    return;
                }
        }
    }

    /// <summary>Esc: abandona o gesto em curso, ou solta a seleção se não houver gesto.</summary>
    public void CancelGesture()
    {
        if (_textTarget is not null)
        {
            CancelText();
            return;
        }

        if (_mode == GestureMode.None)
        {
            if (_selected is null) return;

            _selected = null;
            Changed?.Invoke();
            return;
        }

        var mode = _mode;

        _mode = GestureMode.None;
        _activeHandle = EditorHandle.None;
        _inProgress = null;
        _cropRect = null;

        if (mode is GestureMode.Drawing or GestureMode.Moving or GestureMode.Resizing) CancelChange();
        else Changed?.Invoke();
    }

    // -------------------------------------------------------------- comandos

    public void DeleteSelected()
    {
        if (_step is null || _selected is null) return;

        BeginChange();

        _step.Annotations.Remove(_selected);
        _selected = null;

        CommitChange();
    }

    /// <summary>
    /// Passa o estilo da barra para a anotação selecionada — é o que faz trocar a
    /// cor com a seta na mão recolorir o traço em vez de só mudar o próximo.
    ///
    /// Aplica cor e espessura de uma vez, e não só o campo que acabou de mudar:
    /// o resultado é "o selecionado assume o estilo da barra", que é uma regra que
    /// se explica numa frase.
    /// </summary>
    public void ApplyStyleToSelected()
    {
        if (_step is null || _selected is null) return;

        var scale = Math.Max(ViewScale, 0.01);

        BeginChange();

        _selected.Color = StrokeColor;
        _selected.Thickness = Math.Max(0.5, StrokeThickness / scale);

        if (_selected.Kind == AnnotationKind.Text)
        {
            _selected.FontFamily = FontFamilyName;
            _selected.FontSize = Math.Max(4, FontSizeDip / scale);
        }

        CommitChange();
    }

    /// <summary>
    /// A digitação terminou. Texto vazio apaga a anotação: é como se cancela sem ter
    /// que lembrar do Esc, e evita deixar anotações invisíveis no arquivo.
    /// </summary>
    public void CommitText(string? text)
    {
        var target = _textTarget;
        if (target is null || _step is null) return;

        _textTarget = null;
        var value = text ?? "";

        if (_textIsNew)
        {
            _inProgress = null;

            if (value.Trim().Length == 0)
            {
                CancelChange();
                return;
            }

            target.Text = value;
            _step.Annotations.Add(target);
            _selected = target;

            CommitChange();
            return;
        }

        if (value.Trim().Length == 0)
        {
            _step.Annotations.Remove(target);
            _selected = null;
        }
        else
        {
            target.Text = value;
        }

        CommitChange();
    }

    /// <summary>Esc durante a digitação: nada do que foi digitado vale.</summary>
    public void CancelText()
    {
        if (_textTarget is null) return;

        _textTarget = null;
        _inProgress = null;

        CancelChange();
    }

    // ----------------------------------------------------------------- corte

    /// <summary>
    /// O corte deu certo: desloca as anotações pelo mesmo tanto que a imagem andou
    /// e assume a imagem nova. Chamado pelo ViewModel, que é quem gravou o PNG.
    /// </summary>
    public void CompleteCrop(Rect source, int imageWidth, int imageHeight)
    {
        if (_step is null)
        {
            AbortCrop();
            return;
        }

        AnnotationGeometry.Offset(_step.Annotations, -source.X, -source.Y);

        ImageWidth = imageWidth;
        ImageHeight = imageHeight;
        _selected = null;

        CommitChange();
    }

    /// <summary>O corte falhou: devolve o retrato que <c>PointerUp</c> havia empilhado.</summary>
    public void AbortCrop() => CancelChange();

    // ------------------------------------------------------------- histórico

    /// <summary>
    /// Avisa que uma alteração vai começar. O retrato é da lista de passos inteira
    /// e fica a cargo do <see cref="ScenarioHistory"/>.
    /// </summary>
    private void BeginChange() => _history.Begin(_step?.StepId ?? "");

    private void CommitChange()
    {
        Changed?.Invoke();
        Committed?.Invoke();
    }

    /// <summary>
    /// Desiste da alteração em curso. Quem devolve o retrato para a tela é o
    /// ViewModel, pelo <c>Restored</c> do histórico — por isso aqui não há nada
    /// para restaurar à mão.
    /// </summary>
    private void CancelChange()
    {
        _history.Cancel();
        Changed?.Invoke();
    }

    // -------------------------------------------------------------- suporte

    private Annotation NewAnnotation(AnnotationKind kind)
    {
        // Ver a observação sobre pixels de tela e pixels de imagem na documentação
        // da classe: é aqui que a conversão acontece, uma vez, no nascimento.
        var scale = Math.Max(ViewScale, 0.01);

        return new Annotation
        {
            Kind = kind,
            Color = StrokeColor,
            Thickness = Math.Max(0.5, StrokeThickness / scale),
            FontFamily = FontFamilyName,
            FontSize = Math.Max(4, FontSizeDip / scale)
        };
    }

    private static AnnotationKind ToKind(EditorTool tool) => tool switch
    {
        EditorTool.Pen => AnnotationKind.Pen,
        EditorTool.Line => AnnotationKind.Line,
        EditorTool.Arrow => AnnotationKind.Arrow,
        EditorTool.Shape => AnnotationKind.Shape,
        EditorTool.Highlight => AnnotationKind.Highlight,
        _ => AnnotationKind.Text
    };

    private static bool IsDegenerate(Annotation annotation)
    {
        if (annotation.Kind is AnnotationKind.Pen or AnnotationKind.Highlight) return false;
        if (!AnnotationGeometry.TryGetSegment(annotation, out var start, out var end)) return true;

        return (end - start).Length < 2;
    }
}