using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LiteFlow.Docking;
using LiteFlow.Editing;
using LiteFlow.Export;
using LiteFlow.Models;
using LiteFlow.Platform;
using LiteFlow.Preview;
using LiteFlow.Scenario;
using LiteFlow.Storage;
using LiteFlow.Views;
using LiteQASuite.Core.Events;
using LiteQASuite.Core.Localization;
using LiteQASuite.Core.Modules;
using LiteQASuite.Core.Mvvm;
using LiteQASuite.Core.Notifications;
using Microsoft.Win32;

namespace LiteFlow.ViewModels;

/// <summary>
/// A tela do LiteFlow: o Workspace à direita, o histórico de evidências à
/// esquerda, a evidência selecionada no meio.
///
/// <b>Este ViewModel nasce com o módulo, não com a tela.</b> É a diferença
/// deliberada em relação ao LiteShot, cuja View é preguiçosa: lá a tela é só
/// configuração, aqui ela é o destino das capturas. Um print que chega enquanto o
/// usuário está noutro módulo precisa entrar no cenário do mesmo jeito — e para
/// isso alguém tem que estar de pé segurando a sessão.
///
/// <b>Chegou captura sem cenário aberto (ou com a gravação pausada):</b> a
/// evidência não entra, e o usuário é avisado por toast. Descartar em silêncio
/// seria a pior combinação possível — a pessoa continua capturando meia hora
/// achando que está tudo sendo guardado.
/// </summary>
public sealed class LiteFlowViewModel : ViewModelBase
{
    private static readonly TimeSpan AutoSaveDelay = TimeSpan.FromSeconds(3);

    private readonly ModuleContext _context;
    private readonly IModuleStrings _strings;
    private readonly SettingsStore _settingsStore;
    private readonly LiteFlowSettings _settings;
    private readonly TemplateStore _templates = new();
    private readonly EvidenceCache _cache;
    private readonly AutoSaveScheduler _autoSave;
    private readonly ScenarioHistory _history = new();
    private readonly AnnotationEditor _editor;

    private ScenarioSession? _session;
    private EditorTool _activeTool = EditorTool.Select;
    private EvidenceStepViewModel? _selectedStep;
    private BitmapSource? _currentImage;
    private string _statusMessage = "";
    private bool _isRecording = true;
    private bool _isExporting;
    private bool _exportWord = true;
    private bool _exportPdf = true;
    private bool _isShutdown;

    public LiteFlowViewModel(ModuleContext context, SettingsStore settingsStore, LiteFlowSettings settings)
    {
        _context = context;
        _strings = context.Language.ForModule(LiteFlowModule.ModuleId);
        _settingsStore = settingsStore;
        _settings = settings;

        _cache = new EvidenceCache();
        _autoSave = new AutoSaveScheduler(SaveSnapshotAsync, AutoSaveDelay)
        {
            IsEnabled = settings.AutoSaveEnabled
        };

        _history.Restored += ApplySnapshot;

        // O editor nasce com o estilo que está gravado nas preferências — a cor, a
        // espessura e a fonte são as mesmas da barra, e persistem entre sessões.
        _editor = new AnnotationEditor(_history)
        {
            StrokeColor = settings.PenColor,
            StrokeThickness = settings.PenThickness,
            FontFamilyName = settings.FontFamily,
            FontSizeDip = settings.FontSize
        };

        _editor.Committed += OnAnnotationCommitted;
        _editor.CropRequested += OnCropRequested;

        StartScenarioCommand = new RelayCommand(StartScenario);
        OpenNodeCommand = new RelayCommand(
            parameter => OpenNode(parameter as WorkspaceNode),
            parameter => parameter is WorkspaceNode { IsScenario: true } or WorkspaceNode { IsReport: true });
        RevealNodeCommand = new RelayCommand(
            parameter => RevealNode(parameter as WorkspaceNode),
            parameter => parameter is WorkspaceNode);
        DeleteScenarioCommand = new RelayCommand(
            parameter => DeleteScenario(parameter as WorkspaceNode),
            parameter => parameter is WorkspaceNode { IsScenario: true });
        RestartScenarioCommand = new RelayCommand(RestartScenario, () => _session is not null && Steps.Count > 0);
        RefreshWorkspaceCommand = new RelayCommand(RefreshWorkspace);
        SaveCommand = new RelayCommand(() => _ = SaveManualAsync(), () => _session is not null);
        ToggleRecordingCommand = new RelayCommand(() => IsRecording = !IsRecording, () => _session is not null);
        DeleteStepCommand = new RelayCommand(
            parameter => DeleteStep(parameter as EvidenceStepViewModel ?? SelectedStep),
            _ => _session is not null);
        ImportTemplateCommand = new RelayCommand(ImportTemplate, () => _session is not null);
        RemoveTemplateCommand = new RelayCommand(RemoveTemplate, () => _session is not null && HasTemplate);
        ExportCommand = new RelayCommand(
            () => _ = ExportAsync(),
            () => _session is not null && Steps.Count > 0 && !IsExporting);

        PreviewCommand = new RelayCommand(
            () => _ = PreviewAsync(),
            () => _session is not null && Steps.Count > 0 && !IsExporting);

        OpenScenarioFileCommand = new RelayCommand(OpenScenarioFile);
        OpenFolderCommand = new RelayCommand(OpenScenarioFolder, () => _session is not null);
        ToggleAutoSaveCommand = new RelayCommand(() => AutoSaveEnabled = !AutoSaveEnabled);
        PasteImageCommand = new RelayCommand(PasteImage, () => _session is not null);
        AddBlankCommand = new RelayCommand(AddBlankEvidence, () => _session is not null);

        SetFontFamilyCommand = new RelayCommand(parameter =>
        {
            if (parameter is string family) FontFamilyName = family;
        });

        SetFontSizeCommand = new RelayCommand(parameter =>
        {
            if (parameter is double size) FontSize = size;
            else if (parameter is string text && double.TryParse(text, out var parsed)) FontSize = parsed;
        });

        SetPenColorCommand = new RelayCommand(parameter =>
        {
            if (parameter is string hex) PenColor = hex;
        });

        // O CommandParameter dos botões da barra é a string do nome da ferramenta:
        // é o que o XAML sabe escrever sem precisar de um conversor por botão.
        SelectToolCommand = new RelayCommand(parameter =>
        {
            if (parameter is EditorTool tool) ActiveTool = tool;
            else if (parameter is string name && Enum.TryParse<EditorTool>(name, true, out var parsed)) ActiveTool = parsed;
        });

        // Desfazer e refazer são do cenário, não do editor: a mesma pilha cobre o
        // traço, o corte e a exclusão de evidência.
        UndoCommand = new RelayCommand(
            () => _history.Undo(SelectedStepId), () => _session is not null && _history.CanUndo);
        RedoCommand = new RelayCommand(
            () => _history.Redo(SelectedStepId), () => _session is not null && _history.CanRedo);
        DeleteAnnotationCommand = new RelayCommand(() => _editor.DeleteSelected(), () => _editor.HasSelection);

        RefreshWorkspace();
        PublishSessionState();
    }

    // ---------------------------------------------------------------- coleções

    /// <summary>As evidências do cenário aberto, na ordem do relatório.</summary>
    public ObservableCollection<EvidenceStepViewModel> Steps { get; } = new();

    /// <summary>A árvore squad → ciclo → cenário da aba Workspace.</summary>
    public ObservableCollection<WorkspaceNode> WorkspaceTree { get; } = new();

    /// <summary>Opções do combo de colunas do layout Mobile.</summary>
    public IReadOnlyList<int> MobileColumnOptions { get; } = new[] { 1, 2, 3 };

    // ---------------------------------------------------------------- comandos

    public ICommand StartScenarioCommand { get; }
    public ICommand OpenNodeCommand { get; }
    public ICommand RevealNodeCommand { get; }
    public ICommand DeleteScenarioCommand { get; }
    public ICommand RestartScenarioCommand { get; }
    public ICommand RefreshWorkspaceCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand ToggleRecordingCommand { get; }
    public ICommand DeleteStepCommand { get; }
    public ICommand ImportTemplateCommand { get; }
    public ICommand RemoveTemplateCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand PreviewCommand { get; }
    public ICommand OpenScenarioFileCommand { get; }
    public ICommand OpenFolderCommand { get; }
    public ICommand ToggleAutoSaveCommand { get; }
    public ICommand PasteImageCommand { get; }
    public ICommand AddBlankCommand { get; }
    public ICommand SetFontFamilyCommand { get; }
    public ICommand SetFontSizeCommand { get; }
    public ICommand SetPenColorCommand { get; }
    public ICommand SelectToolCommand { get; }
    public ICommand UndoCommand { get; }
    public ICommand RedoCommand { get; }
    public ICommand DeleteAnnotationCommand { get; }

    // ------------------------------------------------------- editor de anotação

    /// <summary>
    /// O editor de anotação da evidência selecionada. A superfície de desenho se
    /// liga nele; esta propriedade não troca de objeto, só de evidência — ver
    /// <see cref="SelectedStep"/>.
    /// </summary>
    public AnnotationEditor Editor => _editor;

    /// <summary>
    /// A ferramenta ativa da barra. Serve ao editor e também à barra, que marca com
    /// a cor de destaque o botão correspondente.
    /// </summary>
    public EditorTool ActiveTool
    {
        get => _activeTool;
        set
        {
            if (!SetProperty(ref _activeTool, value)) return;
            _editor.Tool = value;
        }
    }

    // --------------------------------------------- barra de ferramentas

    /// <summary>
    /// A paleta do seletor de cor. Doze cores fixas, como o LiteShot — o WPF não
    /// traz seletor de cor, e um diálogo completo do Windows não cabe num swatch de
    /// barra de ferramentas.
    /// </summary>
    public IReadOnlyList<string> PenColors { get; } = new[]
    {
        "#FFE05656", "#FFD9A343", "#FF3FB950", "#FF2563EB",
        "#FF8B5CF6", "#FFEC4899", "#FF14B8A6", "#FFF97316",
        "#FF000000", "#FF6B7280", "#FFFFFFFF", "#FF1E3A8A"
    };

    /// <summary>
    /// O autosave está ligado. É o indicador clicável da barra — desligar deixa o
    /// cenário a cargo do Salvar manual e do Ctrl+S.
    ///
    /// Reverte a decisão de agosto ("sempre ligado, sem toggle") a pedido: num
    /// cenário grande, cada gravação reescreve o <c>.lflow</c> inteiro com as
    /// imagens dentro, e isso se sente.
    /// </summary>
    public bool AutoSaveEnabled
    {
        get => _autoSave.IsEnabled;
        set
        {
            if (_autoSave.IsEnabled == value) return;

            _autoSave.IsEnabled = value;
            _settings.AutoSaveEnabled = value;
            _settingsStore.Save(_settings);

            OnPropertyChanged();
            OnPropertyChanged(nameof(AutoSaveLabel));
        }
    }

    /// <summary>Cor da caneta em <c>#AARRGGBB</c>, persistida nas preferências.</summary>
    public string PenColor
    {
        get => _settings.PenColor;
        set
        {
            if (string.IsNullOrWhiteSpace(value) || _settings.PenColor == value) return;

            _settings.PenColor = value;
            _settingsStore.Save(_settings);

            // Trocar a cor com uma anotação selecionada recolore aquela anotação,
            // em vez de valer só para a próxima — é o que se espera de um editor, e
            // é por isso que a seta serve para corrigir o traço de ontem.
            _editor.StrokeColor = value;
            _editor.ApplyStyleToSelected();

            OnPropertyChanged();
            OnPropertyChanged(nameof(PenColorBrush));
        }
    }

    /// <summary>
    /// A cor como pincel, para o swatch da barra. Congelado: ele atravessa threads
    /// sem risco e o WPF para de observá-lo.
    /// </summary>
    public Brush PenColorBrush
    {
        get
        {
            try
            {
                var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_settings.PenColor));
                brush.Freeze();
                return brush;
            }
            catch (Exception)
            {
                return Brushes.Transparent;
            }
        }
    }

    /// <summary>Espessura do traço, de 1 a 20. Valor fora da faixa é aparado, não recusado.</summary>
    public double PenThickness
    {
        get => _settings.PenThickness;
        set
        {
            var clamped = Math.Clamp(double.IsFinite(value) ? value : 4, 1, 20);
            if (Math.Abs(_settings.PenThickness - clamped) < 0.01) return;

            _settings.PenThickness = clamped;
            _settingsStore.Save(_settings);

            _editor.StrokeThickness = clamped;
            _editor.ApplyStyleToSelected();

            OnPropertyChanged();
        }
    }

    /// <summary>Família da ferramenta Texto e das anotações.</summary>
    public string FontFamilyName
    {
        get => _settings.FontFamily;
        set
        {
            if (string.IsNullOrWhiteSpace(value) || _settings.FontFamily == value) return;

            _settings.FontFamily = value;
            _settingsStore.Save(_settings);

            _editor.FontFamilyName = value;
            _editor.ApplyStyleToSelected();

            OnPropertyChanged();
            OnPropertyChanged(nameof(FontSummary));
        }
    }

    /// <summary>Corpo da ferramenta Texto e das anotações.</summary>
    public double FontSize
    {
        get => _settings.FontSize;
        set
        {
            var clamped = Math.Clamp(double.IsFinite(value) ? value : 14, 6, 200);
            if (Math.Abs(_settings.FontSize - clamped) < 0.01) return;

            _settings.FontSize = clamped;
            _settingsStore.Save(_settings);

            _editor.FontSizeDip = clamped;
            _editor.ApplyStyleToSelected();

            OnPropertyChanged();
            OnPropertyChanged(nameof(FontSummary));
        }
    }

    // ------------------------------------------------------------------ estado

    /// <summary><c>true</c> quando há um cenário aberto. Governa a habilitação da tela inteira.</summary>
    public bool HasScenario => _session is not null;

    /// <summary>
    /// A gravação está ligada. Pausar mantém o cenário aberto e a lente do LiteShot
    /// funcionando — o print continua indo para a área de transferência — mas nada
    /// entra no cenário. É o caminho para tirar um print avulso sem sujar o
    /// relatório.
    /// </summary>
    public bool IsRecording
    {
        get => _isRecording;
        set
        {
            if (!SetProperty(ref _isRecording, value)) return;
            OnPropertyChanged(nameof(RecordingLabel));
            PublishSessionState();
        }
    }

    /// <summary>A evidência aberta no canvas.</summary>
    public EvidenceStepViewModel? SelectedStep
    {
        get => _selectedStep;
        set
        {
            if (!SetProperty(ref _selectedStep, value)) return;

            CurrentImage = value is null ? null : EvidenceCache.LoadFull(value.Step.CachePath);

            // O editor passa a trabalhar nesta evidência. O histórico não é zerado:
            // ele é do cenário inteiro, compartilhado com a linha do tempo.
            _editor.Attach(
                value?.Step,
                CurrentImage?.PixelWidth ?? 0,
                CurrentImage?.PixelHeight ?? 0);

            RaiseSelectedStepProperties();
        }
    }

    /// <summary>A imagem em tamanho real da evidência selecionada.</summary>
    public BitmapSource? CurrentImage
    {
        get => _currentImage;
        private set => SetProperty(ref _currentImage, value);
    }

    /// <summary>Mensagem inline do rodapé (salvou, exportou, falhou ao abrir…).</summary>
    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    /// <summary>Exportação em curso: desabilita o botão e conta ao usuário.</summary>
    public bool IsExporting
    {
        get => _isExporting;
        private set => SetProperty(ref _isExporting, value);
    }

    /// <summary>Rótulo do botão de pausar, que conta o estado atual.</summary>
    public string RecordingLabel => _strings.GetString(IsRecording ? "Toolbar.Recording" : "Toolbar.Paused");

    /// <summary>Rótulo do indicador de autosave, que conta o estado atual.</summary>
    public string AutoSaveLabel => _strings.GetString(AutoSaveEnabled ? "Toolbar.Autosave.On" : "Toolbar.Autosave.Off");

    /// <summary>
    /// O que o botão Fonte mostra. O protótipo marcava a escolha com um visto
    /// dentro do submenu; dizer a escolha no próprio botão informa o mesmo sem
    /// obrigar a abrir o menu para saber em que fonte você está.
    /// </summary>
    public string FontSummary => _strings.GetString("Toolbar.Font.Summary", FontFamilyName, FontSize);

    /// <summary>
    /// A pasta do cenário aberto — é o que o footer mostra, selecionável para
    /// copiar com Ctrl+C. A pasta, e não o <c>.lflow</c>: é ela que você cola no
    /// Explorer ou manda para alguém.
    /// </summary>
    public string ScenarioFolderPath => _session?.FolderPath ?? _strings.GetString("Footer.NoPath");

    // ------------------------------------------------ evidência selecionada

    /// <summary>Habilita o bloco de nota da evidência.</summary>
    public bool HasSelectedStep => _selectedStep is not null;

    /// <summary>
    /// O texto que acompanha a evidência no relatório. É o que transforma uma pilha
    /// de prints num documento que alguém consegue ler.
    /// </summary>
    public string SelectedStepNote
    {
        get => _selectedStep?.Step.Note ?? "";
        set
        {
            if (_selectedStep is null || _selectedStep.Step.Note == value) return;

            _selectedStep.Step.Note = value ?? "";
            _selectedStep.RefreshCaption();
            _history.StepEdited(_selectedStep.Step);

            OnPropertyChanged();
            MarkDirty();
        }
    }

    /// <summary><c>true</c> põe a nota depois da imagem, e não antes.</summary>
    public bool SelectedStepTextBelowImage
    {
        get => _selectedStep?.Step.TextBelowImage ?? false;
        set
        {
            if (_selectedStep is null || _selectedStep.Step.TextBelowImage == value) return;

            _selectedStep.Step.TextBelowImage = value;
            _history.StepEdited(_selectedStep.Step);

            OnPropertyChanged();
            MarkDirty();
        }
    }

    /// <summary>
    /// Evidência que ilustra mas não é um passo executado: sai da numeração da
    /// linha do tempo. Continua no relatório normalmente — o que muda é a contagem.
    /// </summary>
    public bool SelectedStepEvidenceOnly
    {
        get => _selectedStep?.Step.IsEvidenceOnly ?? false;
        set
        {
            if (_selectedStep is null || _selectedStep.Step.IsEvidenceOnly == value) return;

            _selectedStep.Step.IsEvidenceOnly = value;
            _selectedStep.RefreshEvidenceOnly();
            _history.StepEdited(_selectedStep.Step);

            OnPropertyChanged();
            Reindex();
            MarkDirty();
        }
    }

    // -------------------------------------------------- metadados do relatório

    public string ScenarioId => _session?.ScenarioId ?? "";

    public string CycleName => _session?.Cycle ?? "";

    public string SquadName => _session?.Squad ?? "";

    public string FilePrefix
    {
        get => _session?.Document.FilePrefix ?? "";
        set
        {
            SetDocumentValue(value, document => document.FilePrefix, (document, v) => document.FilePrefix = v);

            // Mudar o prefixo pode desfazer a igualdade com o padrão gravado, e a
            // caixa "Salvar como padrão" reflete essa igualdade.
            OnPropertyChanged(nameof(SavePrefixAsDefault));
        }
    }

    public string TestCaseName
    {
        get => _session?.Document.TestCaseName ?? "";
        set => SetDocumentValue(value, document => document.TestCaseName, (document, v) => document.TestCaseName = v);
    }

    public string Executor
    {
        get => _session?.Document.QAName ?? "";
        set => SetDocumentValue(value, document => document.QAName, (document, v) => document.QAName = v);
    }

    public string TestDate
    {
        get => _session?.Document.TestDate ?? "";
        set => SetDocumentValue(value, document => document.TestDate, (document, v) => document.TestDate = v);
    }

    public string Comments
    {
        get => _session?.Document.Comments ?? "";
        set => SetDocumentValue(value, document => document.Comments, (document, v) => document.Comments = v);
    }

    /// <summary>0 = Padrão, 1 = Mobile.</summary>
    public int LayoutIndex
    {
        get => (int)(_session?.Document.ReportLayout ?? ReportLayout.Padrao);
        set
        {
            if (_session is null) return;

            var layout = value == (int)ReportLayout.Mobile ? ReportLayout.Mobile : ReportLayout.Padrao;
            if (_session.Document.ReportLayout == layout) return;

            _session.Document.ReportLayout = layout;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsMobileLayout));
            MarkDirty();
        }
    }

    public bool IsMobileLayout => _session?.Document.ReportLayout == ReportLayout.Mobile;

    public int MobileColumns
    {
        get => _session?.Document.MobileColumns ?? 2;
        set
        {
            if (_session is null || _session.Document.MobileColumns == value) return;

            _session.Document.MobileColumns = value;
            OnPropertyChanged();
            MarkDirty();
        }
    }

    // ----------------------------------------------------------------- template

    /// <summary><c>true</c> quando o cenário tem um template escolhido.</summary>
    public bool HasTemplate => !string.IsNullOrWhiteSpace(_session?.Document.TemplatePath);

    /// <summary>Nome do arquivo de template, ou o texto de "documento em branco".</summary>
    public string TemplateName =>
        TemplateStore.DisplayName(_session?.Document.TemplatePath) ?? _strings.GetString("Template.None");

    /// <summary>
    /// Marcar isto guarda o template do cenário atual como o padrão dos próximos.
    /// Reflete o estado real: fica marcado quando o template do cenário já é o
    /// padrão gravado.
    /// </summary>
    public bool UseTemplateAsDefault
    {
        get => HasTemplate
               && string.Equals(_session!.Document.TemplatePath, _settings.DefaultTemplatePath, StringComparison.OrdinalIgnoreCase);
        set
        {
            if (_session is null) return;

            _settings.DefaultTemplatePath = value ? _session.Document.TemplatePath : "";
            _settingsStore.Save(_settings);
            OnPropertyChanged();
        }
    }

    // ---------------------------------------------------------------- exportação

    /// <summary>Gerar o <c>.docx</c>.</summary>
    public bool ExportWord
    {
        get => _exportWord;
        set => SetProperty(ref _exportWord, value);
    }

    /// <summary>Gerar o <c>.pdf</c> (exige Word ou LibreOffice instalado).</summary>
    public bool ExportPdf
    {
        get => _exportPdf;
        set => SetProperty(ref _exportPdf, value);
    }

    // ------------------------------------------------------------------ textos

    public string LabelSave => _strings.GetString("Toolbar.Save");
    public string LabelStartScenario => _strings.GetString("Workspace.Start");
    public string LabelRefresh => _strings.GetString("Workspace.Refresh");
    public string LabelWorkspaceEmpty => _strings.GetString("Workspace.Empty");
    public string LabelOpen => _strings.GetString("Workspace.Open");
    public string LabelReveal => _strings.GetString("Workspace.Reveal");
    public string LabelDeleteScenario => _strings.GetString("Workspace.DeleteScenario");
    public string LabelRestart => _strings.GetString("Toolbar.Restart");
    public string LabelStepsEmpty => _strings.GetString("Steps.Empty");
    public string LabelDeleteStep => _strings.GetString("Steps.Delete");
    public string LabelEvidenceOnlyBadge => _strings.GetString("Steps.EvidenceOnlyBadge");
    public string LabelEvidenceTitle => _strings.GetString("Evidence.Title");
    public string LabelEvidenceNote => _strings.GetString("Evidence.Note");
    public string LabelTextBelowImage => _strings.GetString("Evidence.TextBelow");
    public string LabelEvidenceOnly => _strings.GetString("Evidence.Only");
    public string LabelPropertiesTitle => _strings.GetString("Properties.Title");
    public string LabelSquad => _strings.GetString("Properties.Squad");
    public string LabelCycle => _strings.GetString("Properties.Cycle");
    public string LabelScenarioId => _strings.GetString("Properties.Id");
    public string LabelPrefix => _strings.GetString("Scenario.Prefix");
    public string LabelTestCase => _strings.GetString("Scenario.TestCase");
    public string LabelExecutor => _strings.GetString("Scenario.Executor");
    public string LabelDate => _strings.GetString("Scenario.Date");
    public string LabelComments => _strings.GetString("Scenario.Comments");
    public string LabelLayout => _strings.GetString("Scenario.Layout");
    public string LabelLayoutPadrao => _strings.GetString("Scenario.Layout.Padrao");
    public string LabelLayoutMobile => _strings.GetString("Scenario.Layout.Mobile");
    public string LabelMobileColumns => _strings.GetString("Scenario.MobileColumns");
    public string LabelTemplateTitle => _strings.GetString("Template.Title");
    public string LabelTemplateImport => _strings.GetString("Template.Import");
    public string LabelTemplateRemove => _strings.GetString("Template.Remove");
    public string LabelTemplateAsDefault => _strings.GetString("Template.AsDefault");
    public string LabelExportTitle => _strings.GetString("Export.Title");
    public string LabelExportHint => _strings.GetString("Export.Hint");
    public string LabelExportRun => _strings.GetString("Export.Run");
    public string LabelExportPreview => _strings.GetString("Export.Preview");

    public string LabelToolbarOpen => _strings.GetString("Toolbar.Open");
    public string LabelToolbarNewScenario => _strings.GetString("Toolbar.NewScenario");
    public string LabelUndo => _strings.GetString("Toolbar.Undo");
    public string LabelRedo => _strings.GetString("Toolbar.Redo");
    public string LabelToolSelect => _strings.GetString("Toolbar.Tool.Select");
    public string LabelToolCrop => _strings.GetString("Toolbar.Tool.Crop");
    public string LabelToolPen => _strings.GetString("Toolbar.Tool.Pen");
    public string LabelToolLine => _strings.GetString("Toolbar.Tool.Line");
    public string LabelToolArrow => _strings.GetString("Toolbar.Tool.Arrow");
    public string LabelToolShape => _strings.GetString("Toolbar.Tool.Shape");
    public string LabelToolHighlight => _strings.GetString("Toolbar.Tool.Highlight");
    public string LabelToolText => _strings.GetString("Toolbar.Tool.Text");
    public string LabelFontFamilyMenu => _strings.GetString("Toolbar.Font.Family");
    public string LabelFontSizeMenu => _strings.GetString("Toolbar.Font.Size");
    public string LabelColor => _strings.GetString("Toolbar.Color");
    public string LabelThickness => _strings.GetString("Toolbar.Thickness");
    public string LabelThicknessShort => _strings.GetString("Toolbar.Thickness.Short");

    // As três ferramentas cujo gesto não é óbvio pelo nome. Caneta, linha, seta,
    // forma e marcador se explicam ao serem usadas; estas três não.
    public string LabelToolSelectHint => _strings.GetString("Toolbar.Tool.Select.Hint");
    public string LabelToolCropHint => _strings.GetString("Toolbar.Tool.Crop.Hint");
    public string LabelToolTextHint => _strings.GetString("Toolbar.Tool.Text.Hint");

    public string LabelFooterCopy => _strings.GetString("Footer.Copy");
    public string LabelFooterOpenFolder => _strings.GetString("Footer.OpenFolder");

    /// <summary>O ícone de pasta do footer. Reaproveita o da árvore do Workspace.</summary>
    public Geometry FolderIcon => Icons.WorkspaceIcons.Cycle;

    // ------------------------------------------------------------------ docas

    /// <summary>
    /// O arranjo das docas gravado nas preferências. A tela monta a partir dele e
    /// devolve o novo por <see cref="SaveDockLayout"/> a cada mudança.
    ///
    /// <b>O ViewModel só guarda e grava.</b> Quem sabe o que é uma borda, uma aba
    /// ou um divisor é o <c>DockContainer</c>, na View — arranjo de tela não é
    /// estado de cenário.
    /// </summary>
    public DockLayout DockLayout => _settings.Docking;

    /// <summary>Grava o arranjo. Chamado pela tela quando um painel muda de borda ou de tamanho.</summary>
    public void SaveDockLayout(DockLayout layout)
    {
        if (layout is null) return;

        _settings.Docking = layout;
        _settingsStore.Save(_settings);
    }

    public string LabelPanelHistory => _strings.GetString("Panels.History");
    public string LabelPanelProperties => _strings.GetString("Panels.Properties");
    public string LabelPanelWorkspace => _strings.GetString("Panels.Workspace");
    public string LabelPasteImage => _strings.GetString("Steps.Paste");
    public string LabelAddBlank => _strings.GetString("Steps.Blank");
    public string LabelSavePrefixDefault => _strings.GetString("Properties.SavePrefixDefault");
    public string LabelScenarioIdReadOnly => _strings.GetString("Properties.Id.ReadOnly");

    /// <summary>
    /// O prefixo atual é o padrão dos próximos cenários. Mesmo padrão do template:
    /// a caixa reflete o estado real em vez de ser um botão disfarçado de checkbox.
    /// </summary>
    public bool SavePrefixAsDefault
    {
        get => _session is not null
               && !string.IsNullOrEmpty(_session.Document.FilePrefix)
               && string.Equals(_session.Document.FilePrefix, _settings.DefaultPrefix, StringComparison.Ordinal);
        set
        {
            if (_session is null) return;

            _settings.DefaultPrefix = value ? _session.Document.FilePrefix : "";
            _settingsStore.Save(_settings);
            OnPropertyChanged();
        }
    }

    // ------------------------------------------------------------- captura

    /// <summary>
    /// Chegou uma captura confirmada. <b>Vem de uma thread de fundo</b> — o
    /// contrato do <c>IEventBus</c> diz que o barramento invoca na thread de quem
    /// publicou e que marshalar é responsabilidade de quem assina.
    /// </summary>
    public void OnCaptureCompleted(CaptureCompletedEvent captureEvent)
    {
        if (_isShutdown) return;

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) return;

        if (dispatcher.CheckAccess()) AddEvidence(captureEvent);
        else dispatcher.BeginInvoke(new Action(() => AddEvidence(captureEvent)));
    }

    private void AddEvidence(CaptureCompletedEvent captureEvent)
    {
        if (_isShutdown) return;

        if (_session is null)
        {
            _context.Notifications.Show(_strings.GetString("Toast.NoScenario"), NotificationKind.Warning);
            return;
        }

        if (!IsRecording)
        {
            _context.Notifications.Show(_strings.GetString("Toast.Paused"), NotificationKind.Warning);
            return;
        }

        // A "tela limpa" do evento não é assunto nosso: é insumo de análise do
        // LiteJson, que assina o mesmo evento por conta própria. Guardá-la aqui
        // dobraria o tamanho do .lflow para nada.
        AppendEvidence(captureEvent.Image, captureEvent.StepId);
    }

    /// <summary>
    /// Põe um PNG no cenário como evidência nova. É o caminho único das três
    /// origens — captura do LiteShot, imagem colada e tela em branco —, para que
    /// numeração, autosave e seleção não tenham três implementações.
    /// </summary>
    /// <param name="png">A imagem. Já em PNG, como o contrato de captura entrega.</param>
    /// <param name="stepId">
    /// O id do LiteShot, quando a evidência vem de uma captura; <c>null</c> gera um
    /// novo. Nunca inventar um id para uma captura: é ele que amarra o passo ao que
    /// o LiteJson viu no mesmo instante.
    /// </param>
    private void AppendEvidence(byte[] png, string? stepId = null)
    {
        if (_session is null) return;

        var step = new EvidenceStep();
        if (!string.IsNullOrEmpty(stepId)) step.StepId = stepId;

        try
        {
            step.CachePath = _cache.Store(step.StepId, png);
        }
        catch (Exception ex)
        {
            // Disco cheio, pasta temporária sem permissão: a evidência se perde, mas
            // o cenário que já está aberto não pode cair junto.
            StatusMessage = _strings.GetString("Status.CaptureFailed", ex.Message);
            _context.Notifications.Show(StatusMessage, NotificationKind.Error);
            return;
        }

        _session.Document.Steps.Add(step);

        // Acrescentar evidência não é desfazível, por decisão — mas os retratos já
        // empilhados foram tirados antes de ela existir, e devolver um deles a
        // tiraria da lista. Ver ScenarioHistory.StepAdded.
        _history.StepAdded(step);

        var stepViewModel = new EvidenceStepViewModel(step, EvidenceCache.LoadThumbnail(step.CachePath));
        Steps.Add(stepViewModel);

        Reindex();
        SelectedStep = stepViewModel;
        MarkDirty();
    }

    /// <summary>
    /// Cola a imagem da área de transferência como evidência. Funciona com a
    /// gravação pausada: pausar é sobre a captura automática do LiteShot, e colar é
    /// um gesto deliberado.
    /// </summary>
    private void PasteImage()
    {
        if (_session is null) return;

        var png = EvidenceImage.FromClipboard();
        if (png is null)
        {
            StatusMessage = _strings.GetString("Status.NoImageInClipboard");
            return;
        }

        AppendEvidence(png);
    }

    /// <summary>Acrescenta uma folha branca — separador ou capa de um bloco.</summary>
    private void AddBlankEvidence()
    {
        if (_session is null) return;
        AppendEvidence(EvidenceImage.CreateBlank());
    }

    /// <summary>
    /// Remove uma evidência da linha do tempo. <b>Entra no histórico</b>: o Ctrl+Z
    /// devolve o print no mesmo lugar, enquanto o cenário estiver aberto.
    ///
    /// Funciona porque o PNG não é apagado junto — ele fica no cache de sessão até
    /// a troca de cenário, e desfazer só devolve o objeto que o apontava. A
    /// confirmação continua aí porque, fechado o cenário, a exclusão é definitiva.
    /// </summary>
    private void DeleteStep(EvidenceStepViewModel? step)
    {
        if (_session is null || step is null) return;

        var answer = MessageBox.Show(
            _strings.GetString("Steps.DeleteConfirm", step.DisplayIndex),
            _strings.GetString("Steps.DeleteTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (answer != MessageBoxResult.Yes) return;

        // O retrato é tirado antes da remoção, e guarda o id da evidência excluída:
        // desfazer traz ela de volta já selecionada, que é o que se quer ver.
        _history.Begin(step.Step.StepId);

        var index = Steps.IndexOf(step);

        Steps.Remove(step);
        _session.Document.Steps.Remove(step.Step);

        // Quando o LiteJson existir, é aqui que sai o aviso de passo excluído — o
        // DTO ainda não está no Core (ver o doc de decisões, seção 7).

        Reindex();
        SelectedStep = Steps.Count == 0 ? null : Steps[Math.Min(index, Steps.Count - 1)];
        MarkDirty();

        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>
    /// Move uma evidência na linha do tempo. É o fim do arrasto que começa no
    /// painel de histórico — ver o code-behind do <c>HistoryPanel</c>.
    ///
    /// <b>Entra no histórico</b>, como a exclusão: Ctrl+Z devolve a ordem anterior.
    /// Sai de graça, porque o retrato já é da lista de passos inteira — reordenar é
    /// a mesma lista com os mesmos objetos noutra ordem.
    ///
    /// <b>A numeração é recalculada</b>, não movida junto: o número da miniatura é
    /// a posição no relatório, e as evidências marcadas como "só evidência" não
    /// consomem número. Depois de mover, quem manda é o <see cref="Reindex"/>.
    /// </summary>
    /// <param name="targetIndex">
    /// A posição onde a linha do indicador foi desenhada, contando a lista
    /// <b>com o item ainda nela</b>. O ajuste de quem sai de trás do alvo é feito
    /// aqui, que é onde se sabe de onde ele veio.
    /// </param>
    public void MoveStep(EvidenceStepViewModel? item, int targetIndex)
    {
        if (_session is null || item is null) return;

        var from = Steps.IndexOf(item);
        if (from < 0) return;

        // Tirar o item de uma posição anterior ao alvo desloca o alvo um para cima.
        var to = targetIndex > from ? targetIndex - 1 : targetIndex;
        to = Math.Clamp(to, 0, Steps.Count - 1);

        if (to == from) return;

        _history.Begin(item.Step.StepId);

        // A coleção da tela é movida; a do documento é refeita pelo mesmo caminho.
        // Mover primeiro a da tela é seguro porque o índice de origem lido acima
        // vale para as duas — elas estão na mesma ordem por construção.
        Steps.Move(from, to);

        _session.Document.Steps.RemoveAt(from);
        _session.Document.Steps.Insert(to, item.Step);

        // Quando o LiteJson existir, é aqui que sai o aviso de passos reordenados —
        // o DTO ainda não está no Core (ver o doc de decisões, seção 9).

        Reindex();

        // Deixa na tela o print que acabou de ser movido: é o que você quer
        // conferir depois de soltar.
        SelectedStep = item;
        MarkDirty();

        CommandManager.InvalidateRequerySuggested();
    }

    // -------------------------------------------------------- editor de anotação

    /// <summary>
    /// Um gesto do editor terminou: a miniatura acompanha, o cenário fica sujo e os
    /// botões de desfazer/refazer reavaliam a habilitação.
    ///
    /// <b>Só no fim do gesto</b>, e não a cada movimento do mouse — ver a separação
    /// entre <c>Changed</c> e <c>Committed</c> no editor.
    /// </summary>
    private void OnAnnotationCommitted()
    {
        RefreshSelectedThumbnail();
        MarkDirty();

        // O RelayCommand se pendura no RequerySuggested, que o WPF dispara nas
        // interações. Um desfazer por atalho de teclado não é uma delas, então aqui
        // o pedido é explícito — senão o botão continuaria cinza depois do Ctrl+Z.
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>
    /// Refaz a miniatura da evidência selecionada <b>com as anotações por cima</b>.
    /// A linha do tempo mostrando o print cru enquanto a tela mostra a seta seria
    /// duas versões da mesma evidência lado a lado.
    ///
    /// Custa uma superfície de 160 pixels, e é por isso que pode acontecer a cada
    /// traço confirmado.
    /// </summary>
    private void RefreshSelectedThumbnail()
    {
        if (_selectedStep is not null) RefreshThumbnail(_selectedStep);
    }

    /// <summary>
    /// A miniatura de uma evidência qualquer — não só a selecionada, porque o
    /// desfazer pode mexer numa que não está na tela.
    ///
    /// A largura real do print é lida do cabeçalho do PNG, sem decodificar a
    /// imagem: as coordenadas das anotações estão em pixels do print, e reduzi-las
    /// para 160 pixels exige saber de quanto era.
    /// </summary>
    private static void RefreshThumbnail(EvidenceStepViewModel step)
    {
        var thumbnail = EvidenceCache.LoadThumbnail(step.Step.CachePath);
        if (thumbnail is null)
        {
            step.Thumbnail = null;
            return;
        }

        if (step.Step.Annotations.Count > 0
            && EvidenceCache.TryReadPixelSize(step.Step.CachePath, out var width, out _)
            && width > 0)
        {
            thumbnail = AnnotationCompositor.ComposeOver(
                thumbnail,
                step.Step.Annotations,
                thumbnail.PixelWidth / (double)width);
        }

        step.Thumbnail = thumbnail;
    }

    /// <summary>
    /// Corta a evidência selecionada. O editor já entregou o retângulo aparado e
    /// inteiro, em pixels da imagem.
    ///
    /// <b>Grava uma versão nova no cache em vez de sobrescrever.</b> A imagem
    /// anterior continua no disco, e é isso que faz o Ctrl+Z devolver o print
    /// inteiro — sem o editor ter que guardar bitmap na memória, que é exatamente o
    /// que o desfazer do LiteShot 1.x fazia e custava sessenta megabytes por nível.
    /// </summary>
    private void OnCropRequested(Rect rect)
    {
        var step = _selectedStep;
        var source = CurrentImage;

        if (step is null || source is null)
        {
            _editor.AbortCrop();
            return;
        }

        try
        {
            var cropped = ImageCropper.Crop(source, rect);
            var png = AnnotationCompositor.EncodePng(cropped);
            var path = _cache.StoreVersion(step.Step.StepId, png, "crop");

            step.Step.CachePath = path;
            CurrentImage = EvidenceCache.LoadFull(path);

            _editor.CompleteCrop(rect, cropped.PixelWidth, cropped.PixelHeight);
        }
        catch (Exception ex)
        {
            // Disco cheio, imagem corrompida: o corte não acontece e o editor
            // devolve o retrato que havia empilhado. A evidência fica como estava.
            _editor.AbortCrop();

            StatusMessage = _strings.GetString("Status.CropFailed", ex.Message);
            _context.Notifications.Show(StatusMessage, NotificationKind.Error);
        }
    }

    // ----------------------------------------------------------- histórico

    /// <summary>O id da evidência na tela, que é o que o histórico guarda junto do retrato.</summary>
    private string SelectedStepId => _selectedStep?.Step.StepId ?? "";

    /// <summary>
    /// Devolve um retrato do histórico para a tela: desfazer, refazer, ou o
    /// abandono de um gesto.
    ///
    /// <b>Reconcilia em vez de reconstruir.</b> A lista de evidências não é
    /// recriada: os <see cref="EvidenceStep"/> que sobreviveram recebem os campos
    /// de volta <i>no mesmo objeto</i>, e os ViewModels deles continuam os mesmos.
    /// Reconstruir tudo custaria quarenta leituras de disco para refazer
    /// miniaturas — a cada clique que não virou nada, porque o abandono de gesto
    /// passa por aqui também. Reconciliando, o caso comum não lê disco nenhum.
    ///
    /// É também o que preserva a rolagem e a seleção da linha do tempo, que um
    /// <c>Clear()</c> seguido de <c>Add()</c> jogaria fora.
    /// </summary>
    private void ApplySnapshot(ScenarioSnapshot snapshot)
    {
        if (_session is null) return;

        var document = _session.Document;

        var liveSteps = new Dictionary<string, EvidenceStep>(StringComparer.Ordinal);
        foreach (var step in document.Steps) liveSteps[step.StepId] = step;

        var liveViewModels = new Dictionary<string, EvidenceStepViewModel>(StringComparer.Ordinal);
        foreach (var item in Steps) liveViewModels[item.Step.StepId] = item;

        var order = new List<EvidenceStepViewModel>(snapshot.Steps.Count);
        var stale = new List<EvidenceStepViewModel>();
        var changed = snapshot.Steps.Count != document.Steps.Count;

        // A ordem anterior, para saber se o que mudou foi só ela: desfazer uma
        // reordenação não troca campo nenhum de passo nenhum, e sem esta lista o
        // cenário não seria marcado como sujo e a nova ordem não seria salva.
        var previousOrder = new List<string>(document.Steps.Count);
        foreach (var step in document.Steps) previousOrder.Add(step.StepId);

        document.Steps.Clear();

        for (var i = 0; i < snapshot.Steps.Count; i++)
        {
            var saved = snapshot.Steps[i];

            if (liveSteps.TryGetValue(saved.StepId, out var live)
                && liveViewModels.TryGetValue(saved.StepId, out var viewModel))
            {
                if (NeedsRedraw(live, saved))
                {
                    stale.Add(viewModel);
                    changed = true;
                }
                else if (!Matches(live, saved))
                {
                    changed = true;
                }

                CopyInto(saved, live);
                document.Steps.Add(live);
                order.Add(viewModel);

                viewModel.RefreshCaption();
                viewModel.RefreshEvidenceOnly();
                continue;
            }

            // Evidência que tinha sido excluída: volta como objeto novo, apontando
            // para o PNG que continuou no cache.
            var restored = saved.Clone();
            document.Steps.Add(restored);

            var created = new EvidenceStepViewModel(restored, null);
            order.Add(created);
            stale.Add(created);
            changed = true;
        }

        if (!changed) changed = !SameOrder(previousOrder, document.Steps);

        SyncSteps(order);
        Reindex();

        foreach (var item in stale) RefreshThumbnail(item);

        var target = FindStep(snapshot.SelectedStepId) ?? (Steps.Count > 0 ? Steps[0] : null);

        if (ReferenceEquals(target, _selectedStep))
        {
            // Mesma evidência na tela — mas a imagem dela pode ter mudado, que é o
            // caso de desfazer um corte. E as anotações viraram clones novos, então
            // a seleção do editor apontaria para objetos mortos.
            CurrentImage = target is null ? null : EvidenceCache.LoadFull(target.Step.CachePath);

            _editor.Attach(
                target?.Step,
                CurrentImage?.PixelWidth ?? 0,
                CurrentImage?.PixelHeight ?? 0);
        }
        else
        {
            SelectedStep = target;
        }

        RaiseSelectedStepProperties();

        if (changed) MarkDirty();

        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>A lista continua na mesma ordem? Só é chamada com as duas do mesmo tamanho.</summary>
    private static bool SameOrder(List<string> previous, List<EvidenceStep> current)
    {
        if (previous.Count != current.Count) return false;

        for (var i = 0; i < current.Count; i++)
        {
            if (!string.Equals(previous[i], current[i].StepId, StringComparison.Ordinal)) return false;
        }

        return true;
    }

    private EvidenceStepViewModel? FindStep(string stepId)
    {
        foreach (var item in Steps)
        {
            if (string.Equals(item.Step.StepId, stepId, StringComparison.Ordinal)) return item;
        }

        return null;
    }

    /// <summary>
    /// Põe a coleção na ordem do retrato mexendo o mínimo: remove o que saiu, move
    /// o que trocou de lugar, insere o que voltou. Um <c>Clear()</c> seguido de
    /// <c>Add()</c> daria no mesmo conteúdo e custaria a rolagem e a seleção.
    /// </summary>
    private void SyncSteps(List<EvidenceStepViewModel> order)
    {
        for (var i = Steps.Count - 1; i >= 0; i--)
        {
            if (!order.Contains(Steps[i])) Steps.RemoveAt(i);
        }

        for (var i = 0; i < order.Count; i++)
        {
            if (i < Steps.Count && ReferenceEquals(Steps[i], order[i])) continue;

            var current = Steps.IndexOf(order[i]);

            if (current >= 0) Steps.Move(current, i);
            else Steps.Insert(i, order[i]);
        }
    }

    /// <summary>Copia o retrato de volta para o objeto vivo, preservando a identidade dele.</summary>
    private static void CopyInto(EvidenceStep source, EvidenceStep target)
    {
        target.Note = source.Note;
        target.TextBelowImage = source.TextBelowImage;
        target.IsEvidenceOnly = source.IsEvidenceOnly;
        target.CachePath = source.CachePath;

        target.Annotations.Clear();
        foreach (var annotation in source.Annotations)
            target.Annotations.Add(annotation.Clone());
    }

    /// <summary>
    /// A miniatura precisa ser refeita? Só quando a imagem ou o desenho mudaram —
    /// nota e marcas não aparecem nela.
    /// </summary>
    private static bool NeedsRedraw(EvidenceStep live, EvidenceStep saved)
    {
        if (!string.Equals(live.CachePath, saved.CachePath, StringComparison.OrdinalIgnoreCase)) return true;
        if (live.Annotations.Count != saved.Annotations.Count) return true;

        for (var i = 0; i < live.Annotations.Count; i++)
        {
            if (!live.Annotations[i].Matches(saved.Annotations[i])) return true;
        }

        return false;
    }

    /// <summary>
    /// O passo está exatamente como no retrato? Serve para não sujar o cenário num
    /// clique que não virou alteração nenhuma.
    /// </summary>
    private static bool Matches(EvidenceStep live, EvidenceStep saved) =>
        string.Equals(live.Note, saved.Note, StringComparison.Ordinal)
        && live.TextBelowImage == saved.TextBelowImage
        && live.IsEvidenceOnly == saved.IsEvidenceOnly;

    // ------------------------------------------------------------- workspace

    private void RefreshWorkspace()
    {
        WorkspaceTree.Clear();

        var workspace = _context.Workspace;
        if (!workspace.IsConfigured) return;

        foreach (var squad in workspace.GetSquads())
        {
            var squadNode = new WorkspaceNode(
                WorkspaceNodeKind.Squad, squad, workspace.EnsureSquad(squad), squad);

            foreach (var cycle in workspace.GetCycles(squad))
            {
                var cycleNode = new WorkspaceNode(
                    WorkspaceNodeKind.Cycle, cycle, workspace.EnsureCycle(squad, cycle), squad, cycle);

                foreach (var scenarioId in workspace.GetScenarios(squad, cycle))
                {
                    // Só entra na árvore quem tem .lflow. A pasta pode existir com só
                    // o .json do LiteJson ou um relatório exportado dentro.
                    var lflowPath = workspace.GetScenarioFilePath(squad, cycle, scenarioId, "lflow");
                    if (!File.Exists(lflowPath)) continue;

                    var folder = Path.GetDirectoryName(lflowPath)!;

                    // Só o cabeçalho do arquivo é lido aqui — ver ScenarioStore.ReadSummary.
                    var summary = ScenarioStore.ReadSummary(lflowPath);

                    var scenarioNode = new WorkspaceNode(
                        WorkspaceNodeKind.Scenario,
                        BuildScenarioLabel(summary.FilePrefix, scenarioId, summary.TestCaseName),
                        folder, squad, cycle, scenarioId);

                    foreach (var report in ListReports(folder))
                        scenarioNode.Children.Add(report);

                    cycleNode.Children.Add(scenarioNode);
                }

                squadNode.Children.Add(cycleNode);
            }

            WorkspaceTree.Add(squadNode);
        }

        SelectCurrentScenario();
    }

    /// <summary>
    /// Deixa o cenário aberto <b>expandido e selecionado</b> na árvore. É o que
    /// faz a aba Workspace abrir mostrando onde você está, em vez de uma árvore
    /// fechada que obriga a procurar de novo o cenário que já está na tela.
    /// </summary>
    private void SelectCurrentScenario()
    {
        if (_session is null) return;

        foreach (var squadNode in WorkspaceTree)
        {
            if (!string.Equals(squadNode.Squad, _session.Squad, StringComparison.OrdinalIgnoreCase)) continue;

            squadNode.IsExpanded = true;

            foreach (var cycleNode in squadNode.Children)
            {
                if (!string.Equals(cycleNode.Cycle, _session.Cycle, StringComparison.OrdinalIgnoreCase)) continue;

                cycleNode.IsExpanded = true;

                foreach (var scenarioNode in cycleNode.Children)
                {
                    if (!string.Equals(scenarioNode.ScenarioId, _session.ScenarioId, StringComparison.OrdinalIgnoreCase))
                        continue;

                    scenarioNode.IsSelected = true;
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Os relatórios exportados de um cenário. O <c>.json</c> do LiteJson não entra:
    /// é artefato de outro módulo, e abrir JSON cru não é coisa que o LiteFlow faça.
    /// </summary>
    private static IReadOnlyList<WorkspaceNode> ListReports(string scenarioFolder)
    {
        List<string> files;

        try
        {
            files = Directory.EnumerateFiles(scenarioFolder)
                .Where(path => path.EndsWith(".docx", StringComparison.OrdinalIgnoreCase)
                            || path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                .OrderBy(path => path, StringComparer.CurrentCulture)
                .ToList();
        }
        catch (IOException)
        {
            return Array.Empty<WorkspaceNode>();
        }

        return files
            .Select(path => new WorkspaceNode(
                path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)
                    ? WorkspaceNodeKind.PdfReport
                    : WorkspaceNodeKind.WordReport,
                Path.GetFileName(path),
                path))
            .ToList();
    }

    /// <summary>
    /// "PED-1042 — Login com senha expirada". O caso de teste é multilinha e pode
    /// ser longo, então vira uma linha só e é cortado — a árvore é um índice, não
    /// o lugar de ler o cenário.
    /// </summary>
    private static string BuildScenarioLabel(string prefix, string scenarioId, string testCaseName)
    {
        // O prefixo cola no ID sem separador: "PED-" + "1042" é "PED-1042", que é
        // como o cenário é chamado no dia a dia e como a pasta costuma se chamar.
        var name = (prefix ?? "").Trim() + scenarioId;

        if (string.IsNullOrWhiteSpace(testCaseName)) return name;

        var flattened = string.Join(' ', testCaseName.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (flattened.Length > 60) flattened = flattened[..57] + "…";

        return $"{name} — {flattened}";
    }

    /// <summary>
    /// O "Abrir" da barra: escolhe um <c>.lflow</c> pelo diálogo do Windows.
    ///
    /// <b>Só abre cenário que esteja dentro do Workspace</b>, e o motivo é
    /// estrutural: o squad e o ciclo do cenário são lidos do caminho
    /// (<c>raiz/squad/ciclo/id/id.lflow</c>). Um <c>.lflow</c> solto numa pasta de
    /// downloads não tem onde encaixar na hierarquia, e abrir sem squad nem ciclo
    /// produziria um cenário que não salva no lugar certo.
    /// </summary>
    private void OpenScenarioFile()
    {
        var root = _context.Workspace.RootPath;
        if (root is null) return;

        var dialog = new OpenFileDialog
        {
            Title = _strings.GetString("Toolbar.Open"),
            Filter = "Cenário do LiteFlow (*.lflow)|*.lflow",
            InitialDirectory = Directory.Exists(root) ? root : ""
        };

        if (dialog.ShowDialog() != true) return;

        var file = Path.GetFullPath(dialog.FileName);
        var rootPath = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);

        if (!file.StartsWith(rootPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            StatusMessage = _strings.GetString("Status.OutsideWorkspace");
            _context.Notifications.Show(StatusMessage, NotificationKind.Warning);
            return;
        }

        var parts = file[(rootPath.Length + 1)..].Split(Path.DirectorySeparatorChar);
        if (parts.Length != 4)
        {
            StatusMessage = _strings.GetString("Status.NotAScenario");
            _context.Notifications.Show(StatusMessage, NotificationKind.Warning);
            return;
        }

        var squad = parts[0];
        var cycle = parts[1];
        var id = parts[2];

        OpenScenario(new WorkspaceNode(
            WorkspaceNodeKind.Scenario, id, Path.GetDirectoryName(file)!, squad, cycle, id));
    }

    /// <summary>Abre a pasta do cenário no Explorer — o botão do footer.</summary>
    private void OpenScenarioFolder()
    {
        if (_session is null) return;
        OpenExternal(_session.FolderPath);
    }

    /// <summary>
    /// O duplo clique e o "Abrir" do menu: cenário abre no editor, relatório abre
    /// no programa padrão do Windows. Squad e ciclo não abrem nada — o duplo clique
    /// neles já expande o nó.
    /// </summary>
    private void OpenNode(WorkspaceNode? node)
    {
        if (node is null) return;

        if (node.IsScenario) OpenScenario(node);
        else if (node.IsReport) OpenExternal(node.FullPath);
    }

    private void OpenExternal(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusMessage = _strings.GetString("Status.OpenExternalFailed", ex.Message);
        }
    }

    /// <summary>
    /// Abre o Explorer: na pasta, quando o nó é pasta; com o arquivo já
    /// selecionado, quando é relatório.
    /// </summary>
    private void RevealNode(WorkspaceNode? node)
    {
        if (node is null) return;

        try
        {
            if (node.IsReport && File.Exists(node.FullPath))
                Process.Start("explorer.exe", $"/select,\"{node.FullPath}\"");
            else if (Directory.Exists(node.FullPath))
                Process.Start(new ProcessStartInfo(node.FullPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusMessage = _strings.GetString("Status.OpenExternalFailed", ex.Message);
        }
    }

    /// <summary>
    /// Manda a pasta do cenário inteira para a Lixeira — o <c>.lflow</c>, o
    /// <c>.json</c> do LiteJson e os relatórios exportados vão juntos, porque é
    /// isso que "excluir o cenário" quer dizer.
    /// </summary>
    private void DeleteScenario(WorkspaceNode? node)
    {
        if (node is null || !node.IsScenario) return;

        var answer = MessageBox.Show(
            _strings.GetString("Workspace.DeleteConfirm", node.DisplayName),
            _strings.GetString("Workspace.DeleteTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (answer != MessageBoxResult.Yes) return;

        // Se o cenário excluído é o que está aberto, fecha antes: um autosave
        // pendente recriaria o .lflow logo depois de a pasta ir para a lixeira.
        if (_session is not null &&
            string.Equals(_session.FolderPath, node.FullPath, StringComparison.OrdinalIgnoreCase))
        {
            CloseSession();
        }

        if (RecycleBin.TryDeleteFolder(node.FullPath, out var errorCode, OwnerHandle()))
        {
            StatusMessage = _strings.GetString("Status.ScenarioDeleted", node.DisplayName);
        }
        else
        {
            // A sessão já foi fechada acima, mas a pasta continua no disco — o
            // cenário reaparece na árvore e pode ser reaberto depois de resolver o
            // motivo (quase sempre um arquivo da pasta aberto noutro programa).
            StatusMessage = _strings.GetString("Status.DeleteFailed", node.DisplayName, errorCode);
            _context.Notifications.Show(StatusMessage, NotificationKind.Error);
        }

        RefreshWorkspace();
    }

    /// <summary>
    /// A janela da casca, para o diálogo de erro do Windows nascer modal a ela. Sem
    /// dono, ele pode aparecer atrás do aplicativo e parecer que nada aconteceu.
    /// </summary>
    private static IntPtr OwnerHandle()
    {
        var window = Application.Current?.MainWindow;
        return window is null ? IntPtr.Zero : new WindowInteropHelper(window).Handle;
    }

    /// <summary>
    /// Recomeçar: apaga todas as evidências e <b>mantém os dados do teste</b>. É o
    /// caso de reexecutar o mesmo cenário do zero — o caso de teste, o executor e o
    /// layout continuam valendo, só os prints é que não.
    /// </summary>
    private void RestartScenario()
    {
        if (_session is null || Steps.Count == 0) return;

        var answer = MessageBox.Show(
            _strings.GetString("Steps.RestartConfirm", Steps.Count),
            _strings.GetString("Steps.RestartTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (answer != MessageBoxResult.Yes) return;

        _session.Document.Steps.Clear();
        Steps.Clear();
        SelectedStep = null;
        _cache.Clear();

        // O cache acabou de ser esvaziado: os retratos do histórico apontariam para
        // PNGs que não existem mais. Recomeçar não é desfazível, por decisão.
        _history.Attach(_session.Document);

        MarkDirty();
        StatusMessage = _strings.GetString("Status.Restarted");
    }

    /// <summary>Fecha o cenário aberto sem abrir outro.</summary>
    private void CloseSession()
    {
        _autoSave.Reset();
        _session = null;

        Steps.Clear();
        SelectedStep = null;
        _cache.Clear();
        _history.Attach(null);

        RaiseScenarioProperties();
        PublishSessionState();
    }

    private void StartScenario()
    {
        var dialogViewModel = new StartScenarioViewModel(_strings, _context.Workspace, _settings);
        var dialog = new StartScenarioDialog
        {
            DataContext = dialogViewModel,
            Owner = Application.Current?.MainWindow
        };

        dialogViewModel.RequestClose += confirmed =>
        {
            dialog.DialogResult = confirmed;
            dialog.Close();
        };

        if (dialog.ShowDialog() != true) return;

        var squad = dialogViewModel.Squad;
        var cycle = dialogViewModel.Cycle;
        var id = dialogViewModel.ScenarioId;

        // Sai do cenário atual com o que estava pendente já no disco — o cache é
        // esvaziado logo abaixo, e um salvamento pendente perderia os PNGs.
        SaveNow();

        try
        {
            var folder = _context.Workspace.EnsureScenarioFolder(squad, cycle, id);
            var filePath = _context.Workspace.GetScenarioFilePath(squad, cycle, id, "lflow");

            var document = new ScenarioDocument
            {
                ScenarioId = id,
                FilePrefix = dialogViewModel.Prefix.Trim(),
                TestCaseName = dialogViewModel.TestCase.Trim(),
                QAName = dialogViewModel.Executor.Trim(),
                TestDate = dialogViewModel.Date.Trim(),
                Comments = dialogViewModel.Comments,
                ReportLayout = dialogViewModel.Layout,
                MobileColumns = dialogViewModel.MobileColumns,
                TemplatePath = File.Exists(_settings.DefaultTemplatePath) ? _settings.DefaultTemplatePath : ""
            };

            // O .lflow nasce antes do evento: quem ouvir o ScenarioStartedEvent tem
            // que encontrar a pasta com o cenário já lá dentro, e não uma pasta que
            // talvez venha a ter algo.
            ScenarioStore.Save(filePath, document);

            _cache.Clear();
            AdoptSession(new ScenarioSession(squad, cycle, id, folder, filePath, document));

            RememberDefaults(dialogViewModel);
            RefreshWorkspace();

            _context.Events.Publish(new ScenarioStartedEvent(id, squad, cycle, folder, DateTime.Now));

            StatusMessage = _strings.GetString("Status.ScenarioStarted", id);
        }
        catch (Exception ex)
        {
            StatusMessage = _strings.GetString("Status.StartFailed", ex.Message);
            _context.Notifications.Show(StatusMessage, NotificationKind.Error);
        }
    }

    private void OpenScenario(WorkspaceNode? node)
    {
        if (node is null || !node.IsScenario) return;
        if (node.Squad is null || node.Cycle is null || node.ScenarioId is null) return;

        var filePath = _context.Workspace.GetScenarioFilePath(node.Squad, node.Cycle, node.ScenarioId, "lflow");
        if (!File.Exists(filePath))
        {
            StatusMessage = _strings.GetString("Status.OpenFailed", filePath);
            return;
        }

        // Sai do cenário atual com o que estava pendente já no disco.
        SaveNow();

        try
        {
            _cache.Clear();

            var document = ScenarioStore.Load(filePath, (stepId, png) => _cache.Store(stepId, png));

            AdoptSession(new ScenarioSession(
                node.Squad, node.Cycle, node.ScenarioId, node.FullPath, filePath, document));

            StatusMessage = _strings.GetString("Status.ScenarioOpened", node.ScenarioId);
        }
        catch (Exception ex)
        {
            StatusMessage = _strings.GetString("Status.OpenFailed", ex.Message);
            _context.Notifications.Show(StatusMessage, NotificationKind.Error);
        }
    }

    /// <summary>Assume um cenário como o cenário aberto e reconstrói a tela em volta dele.</summary>
    private void AdoptSession(ScenarioSession session)
    {
        _autoSave.Reset();
        _session = session;
        _history.Attach(session.Document);

        Steps.Clear();
        foreach (var step in session.Document.Steps)
            Steps.Add(new EvidenceStepViewModel(step, EvidenceCache.LoadThumbnail(step.CachePath)));

        Reindex();
        SelectedStep = Steps.Count > 0 ? Steps[0] : null;

        IsRecording = true;
        RaiseScenarioProperties();
        PublishSessionState();
    }

    // ------------------------------------------------------------------ template

    private void ImportTemplate()
    {
        if (_session is null) return;

        var dialog = new OpenFileDialog
        {
            Title = _strings.GetString("Template.Import"),
            Filter = "Word (*.docx;*.dotx)|*.docx;*.dotx"
        };

        if (dialog.ShowDialog() != true) return;

        try
        {
            var stored = _templates.Import(dialog.FileName);

            _session.Document.TemplatePath = stored;

            // Se o padrão apontava para este mesmo arquivo, ele continua apontando
            // para a cópia nova — reimportar um template corrigido não deve exigir
            // remarcar o checkbox.
            if (string.Equals(TemplateStore.DisplayName(_settings.DefaultTemplatePath),
                              Path.GetFileName(stored), StringComparison.OrdinalIgnoreCase))
            {
                _settings.DefaultTemplatePath = stored;
                _settingsStore.Save(_settings);
            }

            RaiseTemplateProperties();
            MarkDirty();

            StatusMessage = _strings.GetString("Status.TemplateImported", Path.GetFileName(stored));
        }
        catch (Exception ex)
        {
            StatusMessage = _strings.GetString("Status.TemplateFailed", ex.Message);
            _context.Notifications.Show(StatusMessage, NotificationKind.Error);
        }
    }

    private void RemoveTemplate()
    {
        if (_session is null) return;

        _session.Document.TemplatePath = "";
        RaiseTemplateProperties();
        MarkDirty();
    }

    // ---------------------------------------------------------------- exportação

    /// <summary>
    /// Abre a pré-visualização: monta o relatório num PDF temporário e mostra no
    /// visualizador do Edge, dentro de uma janela própria. Nada é gravado na pasta
    /// do cenário — quem grava continua sendo o Exportar.
    ///
    /// <b>As caixas DOCX e PDF não entram na conta aqui.</b> Elas dizem o que a
    /// <i>exportação</i> vai gerar; a pré-visualização é sempre PDF, porque é o
    /// único formato que dá para mostrar paginado dentro da janela — e é
    /// justamente a paginação que se quer conferir.
    /// </summary>
    private async Task PreviewAsync()
    {
        if (_session is null || Steps.Count == 0) return;

        // O relatório sai do que está gravado, igual à exportação: sem isto, você
        // conferiria um PDF sem a nota que acabou de digitar.
        await _autoSave.FlushAsync();

        var flattened = new List<string>();

        try
        {
            var request = new PreviewRequest(
                BuildScenarioLabel(_session.Document.FilePrefix, _session.ScenarioId, ""),
                _session.Document.Clone(),
                await BuildExportItemsAsync(flattened),
                ResolveTemplatePath());

            var previewViewModel = new ReportPreviewViewModel(_strings, request);
            var window = new ReportPreviewWindow
            {
                DataContext = previewViewModel,
                Owner = Application.Current?.MainWindow
            };

            // true significa que o usuário clicou em Exportar dentro da janela: ele
            // conferiu e quer o arquivo, sem ter que fechar e procurar o botão de novo.
            if (window.ShowDialog() != true) return;
        }
        finally
        {
            foreach (var path in flattened) EvidenceCache.TryDelete(path);
        }

        // Fora do finally de propósito: a exportação monta as suas próprias
        // evidências achatadas, e segurar as da pré-visualização até lá só manteria
        // arquivos no disco sem motivo.
        await ExportAsync();
    }

    /// <summary>
    /// Gera o relatório <b>na própria pasta do cenário</b>, ao lado do
    /// <c>.lflow</c>. Não há diálogo de pasta: o cenário já sabe onde mora, e
    /// espalhar o entregável longe da evidência é como se perde relatório.
    /// </summary>
    private async Task ExportAsync()
    {
        if (_session is null || Steps.Count == 0) return;

        if (!ExportWord && !ExportPdf)
        {
            StatusMessage = _strings.GetString("Export.PickFormat");
            return;
        }

        // O relatório sai do que está gravado; salvar antes evita exportar uma nota
        // que ainda estava só na tela.
        await _autoSave.FlushAsync();

        var tags = ExportService.BuildTags(_session.Document);
        var template = ResolveTemplatePath();
        var layout = _session.Document.ReportLayout;
        var columns = _session.Document.MobileColumns;

        var folder = _session.FolderPath;
        var baseName = Path.Combine(folder, BuildReportFileName());
        var docxPath = baseName + ".docx";
        var pdfPath = baseName + ".pdf";

        var wantWord = ExportWord;
        var wantPdf = ExportPdf;

        var flattened = new List<string>();

        IsExporting = true;
        StatusMessage = _strings.GetString("Status.Exporting");

        try
        {
            var items = await BuildExportItemsAsync(flattened);

            await Task.Run(() =>
            {
                if (wantWord && wantPdf)
                {
                    // Monta o documento uma vez só e converte o próprio arquivo —
                    // gerar o .docx duas vezes seria o dobro do trabalho pesado.
                    ExportService.ExportToWord(docxPath, template, tags, items, layout, columns);
                    ExportService.ConvertDocxToPdf(docxPath, pdfPath);
                }
                else if (wantWord)
                {
                    ExportService.ExportToWord(docxPath, template, tags, items, layout, columns);
                }
                else
                {
                    ExportService.ExportToPdf(pdfPath, template, tags, items, layout, columns);
                }
            });

            StatusMessage = _strings.GetString("Status.Exported", folder);
            _context.Notifications.Show(StatusMessage, NotificationKind.Success);

            // O relatório recém-gerado passa a aparecer sob o cenário na árvore.
            RefreshWorkspace();
        }
        catch (Exception ex)
        {
            StatusMessage = _strings.GetString("Status.ExportFailed", ex.Message);
            _context.Notifications.Show(StatusMessage, NotificationKind.Error);
        }
        finally
        {
            foreach (var path in flattened) EvidenceCache.TryDelete(path);
            IsExporting = false;
        }
    }

    /// <summary>
    /// As evidências como o motor de exportação precisa delas — e é aqui que a
    /// anotação vira pixel.
    ///
    /// <b>O motor de exportação não sabe o que é anotação, e continua assim.</b>
    /// Ele recebe um caminho de PNG, como sempre recebeu; quem tem anotação ganha um
    /// PNG achatado num arquivo temporário do cache, apagado quando o relatório
    /// termina. A alternativa — ensinar o <c>WordDocumentEngine</c> a compor — teria
    /// posto a rasterização dentro do <c>Task.Run</c> da exportação, numa thread de
    /// pool, onde o <c>RenderTargetBitmap</c> não é terreno documentado.
    ///
    /// <b>Uma evidência por vez atravessa a memória</b>, que é a mesma propriedade
    /// que o <c>ExportEvidence</c> protege ao passar caminho em vez de bytes: a
    /// composição acontece na thread de interface e a codificação do PNG — a parte
    /// demorada — em segundo plano, o que devolve a vez ao Dispatcher entre
    /// evidências e mantém a tela respondendo.
    /// </summary>
    /// <param name="flattened">
    /// Recebe os caminhos dos temporários gerados, para quem chamou apagá-los.
    /// </param>
    private async Task<IReadOnlyList<ExportEvidence>> BuildExportItemsAsync(List<string> flattened)
    {
        var items = new List<ExportEvidence>(Steps.Count);

        foreach (var step in Steps)
        {
            var data = step.Step;

            // O caminho da maioria das evidências: nada é alocado, nada é gravado.
            if (data.Annotations.Count == 0)
            {
                items.Add(new ExportEvidence(data.CachePath, data.Note, data.TextBelowImage));
                continue;
            }

            var image = EvidenceCache.LoadFull(data.CachePath);

            if (image is null)
            {
                // O PNG do cache sumiu. Perder a anotação é ruim; derrubar a
                // exportação inteira por causa de uma evidência é pior — e o motor
                // já sabe lidar com um caminho que não existe.
                items.Add(new ExportEvidence(data.CachePath, data.Note, data.TextBelowImage));
                continue;
            }

            try
            {
                var composed = AnnotationCompositor.Compose(image, data.Annotations);
                var png = await Task.Run(() => AnnotationCompositor.EncodePng(composed));
                var path = _cache.StoreVersion(data.StepId, png, "flat");

                flattened.Add(path);
                items.Add(new ExportEvidence(path, data.Note, data.TextBelowImage));
            }
            catch (Exception)
            {
                // Mesma regra: sai o print sem anotação, e o relatório sai.
                items.Add(new ExportEvidence(data.CachePath, data.Note, data.TextBelowImage));
            }
        }

        return items;
    }

    /// <summary>
    /// O template do cenário; se ele sumiu do disco, o padrão; se nem esse existe,
    /// documento em branco. Falhar a exportação por causa de um template movido
    /// seria pior do que entregar o relatório sem cabeçalho.
    /// </summary>
    private string ResolveTemplatePath()
    {
        var scenarioTemplate = _session?.Document.TemplatePath ?? "";
        if (!string.IsNullOrWhiteSpace(scenarioTemplate) && File.Exists(scenarioTemplate)) return scenarioTemplate;

        var defaultTemplate = _settings.DefaultTemplatePath;
        return !string.IsNullOrWhiteSpace(defaultTemplate) && File.Exists(defaultTemplate) ? defaultTemplate : "";
    }

    /// <summary>
    /// "<c>PREFIXO ID</c>", sem extensão. O prefixo é do relatório, não da pasta —
    /// a pasta do cenário continua sendo só o ID.
    /// </summary>
    private string BuildReportFileName()
    {
        var prefix = (_session?.Document.FilePrefix ?? "").Trim();
        var id = _session?.ScenarioId ?? "Relatorio";
        var raw = string.IsNullOrEmpty(prefix) ? id : $"{prefix} {id}";

        var invalid = Path.GetInvalidFileNameChars();
        var chars = raw.Trim().ToCharArray();

        for (var i = 0; i < chars.Length; i++)
        {
            if (Array.IndexOf(invalid, chars[i]) >= 0) chars[i] = '_';
        }

        var name = new string(chars).Trim();
        return string.IsNullOrEmpty(name) ? "Relatorio" : name;
    }

    // ------------------------------------------------------------ salvamento

    private void MarkDirty()
    {
        _autoSave.MarkDirty();
        StatusMessage = "";
    }

    private async Task SaveManualAsync()
    {
        if (_session is null) return;

        _autoSave.MarkDirty();
        await _autoSave.FlushAsync();

        if (!_autoSave.IsDirty) StatusMessage = _strings.GetString("Status.Saved");
    }

    /// <summary>
    /// O salvamento em si. Tira uma cópia do documento na thread de interface e só
    /// então escreve em segundo plano — sem isso o escritor percorreria a lista de
    /// passos enquanto o usuário continua capturando.
    /// </summary>
    private Task SaveSnapshotAsync()
    {
        if (_session is null) return Task.CompletedTask;

        var snapshot = _session.Document.Clone();
        var path = _session.FilePath;

        return Task.Run(() =>
        {
            try
            {
                ScenarioStore.Save(path, snapshot);
            }
            catch (Exception ex)
            {
                // O serviço de notificação marshala sozinho, então pode ser chamado daqui.
                _context.Notifications.Show(_strings.GetString("Status.SaveFailed", ex.Message), NotificationKind.Error);
                throw;
            }
        });
    }

    /// <summary>
    /// Grava agora, na thread chamadora. Usado no encerramento e na troca de
    /// cenário, onde não dá para esperar um <c>await</c> voltar.
    /// </summary>
    private void SaveNow()
    {
        if (_session is null || !_autoSave.IsDirty) return;

        try
        {
            ScenarioStore.Save(_session.FilePath, _session.Document.Clone());
            _autoSave.Reset();
        }
        catch (Exception)
        {
            // Best-effort: no encerramento não há mais tela para avisar.
        }
    }

    // ---------------------------------------------------------------- suporte

    /// <summary>
    /// Renumera as evidências. As marcadas como "só evidência" mostram travessão e
    /// não consomem número — é o que faz a contagem da linha do tempo bater com a
    /// contagem dos passos executados.
    /// </summary>
    private void Reindex()
    {
        var number = 1;

        foreach (var step in Steps)
        {
            if (step.Step.IsEvidenceOnly)
            {
                step.DisplayIndex = "—";
            }
            else
            {
                step.DisplayIndex = number.ToString();
                number++;
            }
        }
    }

    /// <summary>
    /// Publica no contexto de sessão o que o LiteShot precisa para dizer, no toast
    /// de confirmação, o que aconteceu com o print. É o único canal entre os dois
    /// módulos aqui — nenhum conhece o outro, e nenhum evento novo foi preciso.
    /// </summary>
    private void PublishSessionState()
    {
        _context.Session.Set(SessionKeys.Recording, _session is not null && IsRecording);
        _context.Session.Set(SessionKeys.ScenarioId, _session?.ScenarioId ?? "");
    }

    private void RememberDefaults(StartScenarioViewModel dialogViewModel)
    {
        _settings.LastSquad = dialogViewModel.Squad;
        _settings.LastCycle = dialogViewModel.Cycle;
        _settings.DefaultPrefix = dialogViewModel.Prefix.Trim();
        _settings.DefaultExecutor = dialogViewModel.Executor.Trim();
        _settings.DefaultLayout = dialogViewModel.Layout;
        _settings.DefaultMobileColumns = dialogViewModel.MobileColumns;

        _settingsStore.Save(_settings);
    }

    private void SetDocumentValue(
        string value,
        Func<ScenarioDocument, string> read,
        Action<ScenarioDocument, string> write,
        [System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
    {
        if (_session is null) return;

        var document = _session.Document;
        if (read(document) == value) return;

        write(document, value ?? "");
        OnPropertyChanged(propertyName);
        MarkDirty();
    }

    private void RaiseSelectedStepProperties()
    {
        OnPropertyChanged(nameof(HasSelectedStep));
        OnPropertyChanged(nameof(SelectedStepNote));
        OnPropertyChanged(nameof(SelectedStepTextBelowImage));
        OnPropertyChanged(nameof(SelectedStepEvidenceOnly));
    }

    private void RaiseTemplateProperties()
    {
        OnPropertyChanged(nameof(HasTemplate));
        OnPropertyChanged(nameof(TemplateName));
        OnPropertyChanged(nameof(UseTemplateAsDefault));
    }

    private void RaiseScenarioProperties()
    {
        OnPropertyChanged(nameof(HasScenario));
        OnPropertyChanged(nameof(ScenarioFolderPath));
        OnPropertyChanged(nameof(ScenarioId));
        OnPropertyChanged(nameof(CycleName));
        OnPropertyChanged(nameof(SquadName));
        OnPropertyChanged(nameof(FilePrefix));
        OnPropertyChanged(nameof(TestCaseName));
        OnPropertyChanged(nameof(Executor));
        OnPropertyChanged(nameof(TestDate));
        OnPropertyChanged(nameof(Comments));
        OnPropertyChanged(nameof(LayoutIndex));
        OnPropertyChanged(nameof(IsMobileLayout));
        OnPropertyChanged(nameof(MobileColumns));
        OnPropertyChanged(nameof(SavePrefixAsDefault));

        RaiseTemplateProperties();
        RaiseSelectedStepProperties();
    }

    /// <summary>
    /// Encerramento: grava o que estiver pendente, para de aceitar capturas e
    /// devolve a pasta temporária. Seguro mesmo que a View nunca tenha sido criada.
    /// </summary>
    public void Shutdown()
    {
        if (_isShutdown) return;
        _isShutdown = true;

        SaveNow();

        _autoSave.Dispose();
        _cache.Dispose();

        _context.Session.Set(SessionKeys.Recording, false);
        _context.Session.Set(SessionKeys.ScenarioId, "");
    }
}