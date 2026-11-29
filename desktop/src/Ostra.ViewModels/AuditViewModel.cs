using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ostra.Core;
using Ostra.Core.Domain;
using Ostra.Core.Export;
using Ostra.Core.Services;

namespace Ostra.ViewModels;

/// <summary>Who changed what and when, filtered by date, kind and action, with a before and after view.</summary>
public sealed partial class AuditViewModel : PageViewModel
{
    private const string AnyKind = "Everything";
    private const string AnyAction = "All actions";

    private readonly Books _books;
    private IReadOnlyList<AuditItem> _all = Array.Empty<AuditItem>();
    private DateOnly _from;
    private DateOnly _to;
    private bool _loading;

    public AuditViewModel(Books books)
        : base("Audit trail")
    {
        _books = books;
        DateOnly today = books.Clock.Today;
        _fromText = DateInput.ToDisplay(new DateOnly(today.Year, today.Month, 1));
        _toText = DateInput.ToDisplay(today);
    }

    public ObservableCollection<AuditItem> Rows { get; } = new();

    public ObservableCollection<string> Kinds { get; } = new() { AnyKind };

    public ObservableCollection<string> Actions { get; } = new() { AnyAction };

    [ObservableProperty]
    private string _fromText;

    [ObservableProperty]
    private string _toText;

    [ObservableProperty]
    private string _kind = AnyKind;

    [ObservableProperty]
    private string _action = AnyAction;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelected), nameof(SelectedWhen), nameof(HasNoDetails))]
    private AuditItem? _selected;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    private bool _hasRows;

    public bool HasSelected => Selected is not null;

    public bool HasNoDetails => Selected is { Changes.Count: 0 };

    public string SelectedWhen => Selected is { } s ? $"{s.Action} {s.When}" : string.Empty;

    public override void Refresh()
    {
        Status = string.Empty;
        StatusIsError = false;
        _loading = true;
        Try(() => _all = _books.AuditTrail.List());
        Fill(Kinds, AnyKind, _all.Select(i => i.Kind));
        Fill(Actions, AnyAction, _all.Select(i => i.Action));
        // Rebuilding the lists clears a combo box's selection, so put it back.
        string kind = Kind, action = Action;
        Kind = Kinds.Contains(kind) ? kind : AnyKind;
        Action = Actions.Contains(action) ? action : AnyAction;
        _loading = false;
        Apply();
    }

    public string SuggestFileName(string extension) => $"Audit trail {_from:dd-MM-yyyy} to {_to:dd-MM-yyyy}{extension}";

    partial void OnFromTextChanged(string value) => Apply();

    partial void OnToTextChanged(string value) => Apply();

    partial void OnKindChanged(string value) => Apply();

    partial void OnActionChanged(string value) => Apply();

    [RelayCommand(CanExecute = nameof(HasRows))]
    private void Export(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        ReportDocument doc = AuditTrail.Report(Rows.ToList(), _from, _to, _books.Clock.UtcNow.AddMinutes(330));
        bool pdf = path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
        Run(new BusyState(pdf ? "Making the PDF" : "Making the Excel file", "This takes a few seconds.", "Exporting…"), () =>
        {
            try
            {
                if (pdf)
                {
                    Exporters.ToPdf(doc, path);
                }
                else
                {
                    Exporters.ToExcel(doc, path);
                }

                Ok($"Saved {Path.GetFileName(path)}.");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Fail(new Problem("The file was not saved", "It may be open in another program. Close it and try again.", "Try again", () => Export(path)), ex.Message);
            }
        });
    }

    private void Apply()
    {
        if (_loading)
        {
            return;
        }

        AuditItem? keep = Selected;
        Rows.Clear();
        if (!DateInput.TryParse(FromText, _books.Clock.Today, out _from) || !DateInput.TryParse(ToText, _books.Clock.Today, out _to))
        {
            Fail("Type both dates as dd/MM/yyyy.");
        }
        else
        {
            Status = string.Empty;
            StatusIsError = false;
            foreach (AuditItem i in _all)
            {
                DateOnly day = DateOnly.FromDateTime(i.At);
                if (day >= _from && day <= _to && (Kind == AnyKind || i.Kind == Kind) && (Action == AnyAction || i.Action == Action))
                {
                    Rows.Add(i);
                }
            }
        }

        HasRows = Rows.Count > 0;
        Selected = Rows.FirstOrDefault(r => r.Id == keep?.Id) ?? Rows.FirstOrDefault();
    }

    private static void Fill(ObservableCollection<string> list, string any, IEnumerable<string> values)
    {
        // Add what is new and keep the rest, so the selected item stays selected.
        foreach (string v in values.Distinct().Order().Where(v => !list.Contains(v)))
        {
            list.Add(v);
        }
    }
}
