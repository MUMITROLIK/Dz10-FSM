using System.Text.Json;
using System.Text.Json.Serialization;

var runner = new UnifiedQualityGateRunner();
return runner.Run(args);

public sealed class UnifiedQualityGateRunner
{
    public int Run(string[] args)
    {
        if (args.Length == 0)
        {
            RunDemo();
            return 0;
        }

        return args[0].ToLowerInvariant() switch
        {
            "single" when args.Length == 2 => RunSingle(args[1]),
            "compare" when args.Length == 3 => RunCompare(args[1], args[2]),
            "task1" => RunSingle(Path.Combine("gate1", "warehouse-picking.json")),
            "task2" => RunCompare(
                Path.Combine("gate2", "loan-request-v1.json"),
                Path.Combine("gate2", "loan-request-v2.json")),
            "task3" => RunDiffOnly(
                Path.Combine("gate3", "ticket-escalation-v1.json"),
                Path.Combine("gate3", "ticket-escalation-v2.json")),
            "help" or "--help" or "-h" => PrintHelp(),
            _ => PrintHelp()
        };
    }

    private void RunDemo()
    {
        Console.WriteLine("Запуск перевірок якості FSM-моделей");
        Console.WriteLine();
        RunSingle(Path.Combine("gate1", "warehouse-picking.json"));
        Console.WriteLine();
        RunCompare(
            Path.Combine("gate2", "loan-request-v1.json"),
            Path.Combine("gate2", "loan-request-v2.json"));
        Console.WriteLine();
        RunDiffOnly(
            Path.Combine("gate3", "ticket-escalation-v1.json"),
            Path.Combine("gate3", "ticket-escalation-v2.json"));
    }

    private static int PrintHelp()
    {
        Console.WriteLine("Використання:");
        Console.WriteLine("  dotnet run -- single <model.json>");
        Console.WriteLine("  dotnet run -- compare <v1.json> <v2.json>");
        Console.WriteLine("  dotnet run -- task1");
        Console.WriteLine("  dotnet run -- task2");
        Console.WriteLine("  dotnet run -- task3");
        return 1;
    }

    private static int RunSingle(string path)
    {
        Console.WriteLine("РЕЖИМ: single");
        Console.WriteLine($"МОДЕЛЬ: {path}");

        var model = FsmModel.Load(path);
        var checks = new List<GateCheckResult>
        {
            FsmValidator.SchemaCheck(model),
            FsmValidator.DeterminismCheck(model),
            FsmValidator.ReferenceIntegrityCheck(model)
        };

        Console.WriteLine("=== ТАБЛИЦЯ GATE-ПЕРЕВІРОК ===");
        foreach (var check in checks)
        {
            Console.WriteLine($"{check.Name,-24} {check.Status}");
            foreach (var message in check.Messages)
            {
                Console.WriteLine($"  - {message}");
            }
        }

        var allowed = checks.All(check => check.Passed);
        Console.WriteLine(allowed ? "MERGE ALLOWED" : "MERGE BLOCKED");
        return allowed ? 0 : 2;
    }

    private static int RunCompare(string v1Path, string v2Path)
    {
        Console.WriteLine("РЕЖИМ: compare");
        Console.WriteLine($"V1: {v1Path}");
        Console.WriteLine($"V2: {v2Path}");

        var oldModel = FsmModel.Load(v1Path);
        var newModel = FsmModel.Load(v2Path);
        var compatibility = CompatibilityChecker.Compare(oldModel, newModel);
        var diff = DiffReporter.Build(oldModel, newModel);

        CompatibilityReporter.Print(compatibility);
        Console.WriteLine();
        DiffReporter.Print(diff);

        Console.WriteLine(compatibility.IsCompatible ? "FINAL STATUS: COMPATIBLE" : "FINAL STATUS: BREAKING");
        return 0;
    }

    private static int RunDiffOnly(string v1Path, string v2Path)
    {
        Console.WriteLine("РЕЖИМ: diff");
        Console.WriteLine($"V1: {v1Path}");
        Console.WriteLine($"V2: {v2Path}");

        var oldModel = FsmModel.Load(v1Path);
        var newModel = FsmModel.Load(v2Path);
        var diff = DiffReporter.Build(oldModel, newModel);

        DiffReporter.Print(diff);
        Console.WriteLine($"FINAL STATUS: DIFF_READY_{diff.RiskLevel}");
        return 0;
    }
}

public sealed record FsmModel(
    string Name,
    string InitialState,
    string UnknownPolicy,
    List<string> States,
    List<string> Events,
    List<string> TerminalStates,
    List<FsmTransition> Transitions)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static FsmModel Load(string path)
    {
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<FsmModel>(json, Options)
            ?? throw new InvalidOperationException($"Model file is empty or invalid: {path}");
    }
}

public sealed record FsmTransition(
    [property: JsonPropertyName("from")] string From,
    [property: JsonPropertyName("event")] string Event,
    [property: JsonPropertyName("to")] string To)
{
    public string Key => $"{From} --{Event}--> {To}";
    public string DeterminismKey => $"{From}::{Event}";
}

public sealed record GateCheckResult(string Name, bool Passed, List<string> Messages)
{
    public string Status => Passed ? "PASS" : "FAIL";
}

public static class FsmValidator
{
    private static readonly HashSet<string> AllowedUnknownPolicies = new(StringComparer.OrdinalIgnoreCase)
    {
        "ignore",
        "reject"
    };

    public static GateCheckResult SchemaCheck(FsmModel model)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(model.Name))
        {
            errors.Add("поле name є обов'язковим");
        }

        if (model.States.Count < 2)
        {
            errors.Add("потрібно щонайменше два стани");
        }

        if (model.Events.Count == 0)
        {
            errors.Add("потрібна щонайменше одна подія");
        }

        if (model.Transitions.Count == 0)
        {
            errors.Add("потрібен щонайменше один перехід");
        }

        if (!AllowedUnknownPolicies.Contains(model.UnknownPolicy))
        {
            errors.Add("unknownPolicy має бути ignore або reject");
        }

        return Result("schema-check", errors);
    }

    public static GateCheckResult DeterminismCheck(FsmModel model)
    {
        var errors = model.Transitions
            .GroupBy(transition => transition.DeterminismKey, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Select(transition => transition.To).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
            .Select(group => $"недетермінований перехід для {group.Key}")
            .ToList();

        return Result("determinism", errors);
    }

    public static GateCheckResult ReferenceIntegrityCheck(FsmModel model)
    {
        var states = model.States.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var events = model.Events.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();

        if (!states.Contains(model.InitialState))
        {
            errors.Add($"initialState '{model.InitialState}' не оголошено у states");
        }

        errors.AddRange(model.TerminalStates
            .Where(state => !states.Contains(state))
            .Select(state => $"термінальний стан '{state}' не оголошено у states"));

        foreach (var transition in model.Transitions)
        {
            if (!states.Contains(transition.From))
            {
                errors.Add($"початковий стан переходу '{transition.From}' не оголошено у states");
            }

            if (!states.Contains(transition.To))
            {
                errors.Add($"цільовий стан переходу '{transition.To}' не оголошено у states");
            }

            if (!events.Contains(transition.Event))
            {
                errors.Add($"подію переходу '{transition.Event}' не оголошено у events");
            }
        }

        return Result("reference-integrity", errors);
    }

    private static GateCheckResult Result(string name, List<string> errors)
    {
        return errors.Count == 0
            ? new GateCheckResult(name, true, ["перевірку пройдено"])
            : new GateCheckResult(name, false, errors);
    }
}

public sealed record CompatibilityReport(List<string> CompatibleChanges, List<string> BreakingChanges)
{
    public bool IsCompatible => BreakingChanges.Count == 0;
}

public static class CompatibilityChecker
{
    public static CompatibilityReport Compare(FsmModel oldModel, FsmModel newModel)
    {
        var compatible = new List<string>();
        var breaking = new List<string>();

        CompareSet("стан", oldModel.States, newModel.States, compatible, breaking);
        CompareSet("подію", oldModel.Events, newModel.Events, compatible, breaking);
        CompareTransitions(oldModel.Transitions, newModel.Transitions, compatible, breaking);

        if (!string.Equals(oldModel.UnknownPolicy, newModel.UnknownPolicy, StringComparison.OrdinalIgnoreCase))
        {
            breaking.Add($"unknownPolicy змінено з '{oldModel.UnknownPolicy}' на '{newModel.UnknownPolicy}', а поведінка для невідомих подій є частиною контракту");
        }

        return new CompatibilityReport(compatible, breaking);
    }

    private static void CompareSet(string label, IEnumerable<string> oldValues, IEnumerable<string> newValues, List<string> compatible, List<string> breaking)
    {
        var oldSet = oldValues.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var newSet = newValues.ToHashSet(StringComparer.OrdinalIgnoreCase);

        compatible.AddRange(newSet.Except(oldSet, StringComparer.OrdinalIgnoreCase)
            .Order()
            .Select(value => $"додано {label} '{value}' - модель розширено без видалення наявної поведінки"));

        breaking.AddRange(oldSet.Except(newSet, StringComparer.OrdinalIgnoreCase)
            .Order()
            .Select(value => $"видалено {label} '{value}' - це може зламати наявні сценарії або маршрути процесу"));
    }

    private static void CompareTransitions(IEnumerable<FsmTransition> oldTransitions, IEnumerable<FsmTransition> newTransitions, List<string> compatible, List<string> breaking)
    {
        var oldSet = oldTransitions.Select(transition => transition.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var newSet = newTransitions.Select(transition => transition.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

        compatible.AddRange(newSet.Except(oldSet, StringComparer.OrdinalIgnoreCase)
            .Order()
            .Select(value => $"додано перехід '{value}' - з'явився новий доступний маршрут"));

        breaking.AddRange(oldSet.Except(newSet, StringComparer.OrdinalIgnoreCase)
            .Order()
            .Select(value => $"видалено перехід '{value}' - змінено наявний маршрут"));
    }
}

public static class CompatibilityReporter
{
    public static void Print(CompatibilityReport report)
    {
        Console.WriteLine("=== СУМІСНІ ЗМІНИ ===");
        PrintList(report.CompatibleChanges);
        Console.WriteLine("=== BREAKING-ЗМІНИ ===");
        PrintList(report.BreakingChanges);
        Console.WriteLine(report.IsCompatible ? "COMPATIBLE" : "BREAKING");
    }

    private static void PrintList(List<string> values)
    {
        if (values.Count == 0)
        {
            Console.WriteLine("- немає");
            return;
        }

        foreach (var value in values)
        {
            Console.WriteLine($"- {value}");
        }
    }
}

public sealed record DiffReport(
    List<string> AddedStates,
    List<string> RemovedStates,
    List<string> AddedEvents,
    List<string> RemovedEvents,
    List<string> AddedTransitions,
    List<string> RemovedTransitions,
    string RiskLevel);

public static class DiffReporter
{
    public static DiffReport Build(FsmModel oldModel, FsmModel newModel)
    {
        var addedStates = Added(oldModel.States, newModel.States);
        var removedStates = Removed(oldModel.States, newModel.States);
        var addedEvents = Added(oldModel.Events, newModel.Events);
        var removedEvents = Removed(oldModel.Events, newModel.Events);
        var addedTransitions = Added(oldModel.Transitions.Select(transition => transition.Key), newModel.Transitions.Select(transition => transition.Key));
        var removedTransitions = Removed(oldModel.Transitions.Select(transition => transition.Key), newModel.Transitions.Select(transition => transition.Key));

        var riskLevel = CalculateRisk(removedStates, removedEvents, removedTransitions, addedStates, addedEvents, addedTransitions, oldModel.UnknownPolicy, newModel.UnknownPolicy);

        return new DiffReport(addedStates, removedStates, addedEvents, removedEvents, addedTransitions, removedTransitions, riskLevel);
    }

    public static void Print(DiffReport report)
    {
        Console.WriteLine("=== СТАНИ ===");
        Console.WriteLine($"Додано: {Format(report.AddedStates)}");
        Console.WriteLine($"Видалено: {Format(report.RemovedStates)}");
        Console.WriteLine("=== ПОДІЇ ===");
        Console.WriteLine($"Додано: {Format(report.AddedEvents)}");
        Console.WriteLine($"Видалено: {Format(report.RemovedEvents)}");
        Console.WriteLine("=== ПЕРЕХОДИ ===");
        Console.WriteLine($"Додано: {Format(report.AddedTransitions)}");
        Console.WriteLine($"Видалено: {Format(report.RemovedTransitions)}");
        Console.WriteLine($"=== РІВЕНЬ РИЗИКУ: {report.RiskLevel} ===");
    }

    private static List<string> Added(IEnumerable<string> oldValues, IEnumerable<string> newValues)
    {
        return newValues.Except(oldValues, StringComparer.OrdinalIgnoreCase).Order().ToList();
    }

    private static List<string> Removed(IEnumerable<string> oldValues, IEnumerable<string> newValues)
    {
        return oldValues.Except(newValues, StringComparer.OrdinalIgnoreCase).Order().ToList();
    }

    private static string CalculateRisk(
        List<string> removedStates,
        List<string> removedEvents,
        List<string> removedTransitions,
        List<string> addedStates,
        List<string> addedEvents,
        List<string> addedTransitions,
        string oldUnknownPolicy,
        string newUnknownPolicy)
    {
        if (removedStates.Count > 0
            || removedEvents.Count > 0
            || removedTransitions.Count > 0
            || !string.Equals(oldUnknownPolicy, newUnknownPolicy, StringComparison.OrdinalIgnoreCase))
        {
            return "HIGH";
        }

        var addedChangeCount = addedStates.Count + addedEvents.Count + addedTransitions.Count;
        return addedChangeCount switch
        {
            0 => "LOW",
            <= 2 => "LOW",
            <= 5 => "MEDIUM",
            _ => "HIGH"
        };
    }

    private static string Format(List<string> values)
    {
        return values.Count == 0 ? "[]" : $"[{string.Join(", ", values)}]";
    }
}
