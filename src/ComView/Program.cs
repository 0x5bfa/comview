using Newtonsoft.Json;
using OleViewDotNet;
using OleViewDotNet.Database;
using OleViewDotNet.Utilities.Format;
using Spectre.Console;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace ComView;

internal static class Program
{
    private const string SchemaVersion = "1";
    private const int ExitSuccess = 0;
    private const int ExitInvalidArguments = 1;
    private const int ExitNotFound = 2;
    private const int ExitRuntimeError = 3;

    private static int Main(string[] args)
    {
        try
        {
            CliRequest request = CliParser.Parse(args);
            if (request.ShowHelp)
            {
                Console.Out.WriteLine(HelpText.Get(request.Command));
                return ExitSuccess;
            }

            if (request.ShowVersion)
            {
                Console.Out.WriteLine(GetVersion());
                return ExitSuccess;
            }

            ConfigureConsole(request);
            return Execute(request);
        }
        catch (CliException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return ExitInvalidArguments;
        }
        catch (ItemNotFoundException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return ExitNotFound;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return ExitRuntimeError;
        }
    }

    private static int Execute(CliRequest request)
    {
        switch (request.Command)
        {
            case "gui":
                RunGui(request);
                return ExitSuccess;
            case "diff":
                return ExecuteDiff(request);
        }

        COMRegistry registry = LoadRegistry(request);
        switch (request.Command)
        {
            case "overview":
                return ExecuteOverview(request, registry);
            case "classes":
                return ExecuteClasses(request, registry);
            case "class":
                return ExecuteClass(request, registry);
            case "interfaces":
                return ExecuteInterfaces(request, registry);
            case "interface":
                return ExecuteInterface(request, registry);
            case "appids":
                return ExecuteAppIds(request, registry);
            case "typelibs":
                return ExecuteTypeLibs(request, registry);
            case "runtime-classes":
                return ExecuteRuntimeClasses(request, registry);
            case "save":
                registry.Save(Path.GetFullPath(RequireSingleArgument(request, "save path")));
                if (!request.Json)
                {
                    AnsiConsole.MarkupLineInterpolated($"Saved COM database to [green]{Path.GetFullPath(request.Arguments[0])}[/]");
                }
                else
                {
                    JsonWriter.Write(new JsonEnvelope<object>
                    {
                        SchemaVersion = SchemaVersion,
                        Command = "save",
                        Source = GetSourceDescription(request),
                        Count = 1,
                        Item = new { path = Path.GetFullPath(request.Arguments[0]) }
                    });
                }
                return ExitSuccess;
            default:
                throw new CliException($"Unknown command '{request.Command}'.");
        }
    }

    private static int ExecuteOverview(CliRequest request, COMRegistry registry)
    {
        OverviewDto overview = DtoMapper.MapOverview(registry, GetSourceDescription(request));
        if (request.Json)
        {
            JsonWriter.Write(new JsonEnvelope<OverviewDto>
            {
                SchemaVersion = SchemaVersion,
                Command = "overview",
                Source = overview.Source,
                Count = 1,
                Item = overview
            });
        }
        else
        {
            HumanRenderer.RenderOverview(overview);
        }
        return ExitSuccess;
    }

    private static int ExecuteClasses(CliRequest request, COMRegistry registry)
    {
        IEnumerable<COMCLSIDEntry> query = registry.Clsids.Values;
        query = ApplyTextFilter(query, request.Filter, c => new[]
        {
            c.Name,
            FormatGuid(c.Clsid),
            c.DefaultServer,
            c.DefaultCmdLine,
            string.Join(";", c.ProgIds)
        });

        if (!string.IsNullOrWhiteSpace(request.ServerType))
        {
            if (!Enum.TryParse(request.ServerType, true, out COMServerType serverType))
            {
                throw new CliException($"Invalid server type '{request.ServerType}'.");
            }
            query = query.Where(c => c.Servers.ContainsKey(serverType));
        }

        if (request.ElevatedOnly)
        {
            query = query.Where(c => c.CanElevate);
        }

        query = ApplySourceFilter(query, request.Source);
        List<ClassDto> items = query
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Clsid)
            .Take(request.Limit)
            .Select(DtoMapper.MapClassSummary)
            .ToList();

        if (request.Json)
        {
            JsonWriter.Write(JsonEnvelope<ClassDto>.ForItems(SchemaVersion, "classes", GetSourceDescription(request), items));
        }
        else
        {
            HumanRenderer.RenderClasses(items);
        }
        return ExitSuccess;
    }

    private static int ExecuteClass(CliRequest request, COMRegistry registry)
    {
        string value = RequireSingleArgument(request, "clsid-or-progid");
        COMCLSIDEntry entry = ResolveClass(registry, value);
        if (entry is null)
        {
            throw new ItemNotFoundException($"COM class '{value}' was not found.");
        }

        ClassDetailDto item = DtoMapper.MapClassDetail(entry);
        if (request.Json)
        {
            JsonWriter.Write(JsonEnvelope<ClassDetailDto>.ForItem(SchemaVersion, "class", GetSourceDescription(request), item));
        }
        else
        {
            HumanRenderer.RenderClass(item);
        }
        return ExitSuccess;
    }

    private static int ExecuteInterfaces(CliRequest request, COMRegistry registry)
    {
        IEnumerable<COMInterfaceEntry> query = registry.Interfaces.Values;
        query = ApplyTextFilter(query, request.Filter, i => new[]
        {
            i.Name,
            FormatGuid(i.Iid),
            FormatGuid(i.ProxyClsid),
            i.Base,
            i.RuntimeTypeName
        });

        if (request.ProxyOnly)
        {
            query = query.Where(i => i.HasProxy);
        }

        List<InterfaceDto> items = query
            .OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.Iid)
            .Take(request.Limit)
            .Select(DtoMapper.MapInterface)
            .ToList();

        if (request.Json)
        {
            JsonWriter.Write(JsonEnvelope<InterfaceDto>.ForItems(SchemaVersion, "interfaces", GetSourceDescription(request), items));
        }
        else
        {
            HumanRenderer.RenderInterfaces(items);
        }
        return ExitSuccess;
    }

    private static int ExecuteInterface(CliRequest request, COMRegistry registry)
    {
        string value = RequireSingleArgument(request, "iid-or-name");
        COMInterfaceEntry entry = ResolveInterface(registry, value);
        if (entry is null)
        {
            throw new ItemNotFoundException($"COM interface '{value}' was not found.");
        }

        InterfaceDetailDto item = DtoMapper.MapInterfaceDetail(entry);
        if (request.IncludeSourceCode)
        {
            item.SourceCode = TryFormatSourceCode(registry, entry);
        }

        if (request.Json)
        {
            JsonWriter.Write(JsonEnvelope<InterfaceDetailDto>.ForItem(SchemaVersion, "interface", GetSourceDescription(request), item));
        }
        else
        {
            HumanRenderer.RenderInterface(item);
        }
        return ExitSuccess;
    }

    private static int ExecuteAppIds(CliRequest request, COMRegistry registry)
    {
        List<AppIdDto> items = registry.AppIDs.Values
            .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => a.AppId)
            .Take(request.Limit)
            .Select(DtoMapper.MapAppId)
            .ToList();

        if (request.Json)
        {
            JsonWriter.Write(JsonEnvelope<AppIdDto>.ForItems(SchemaVersion, "appids", GetSourceDescription(request), items));
        }
        else
        {
            HumanRenderer.RenderAppIds(items);
        }
        return ExitSuccess;
    }

    private static int ExecuteTypeLibs(CliRequest request, COMRegistry registry)
    {
        List<TypeLibDto> items = registry.Typelibs.Values
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.TypelibId)
            .Take(request.Limit)
            .Select(DtoMapper.MapTypeLib)
            .ToList();

        if (request.Json)
        {
            JsonWriter.Write(JsonEnvelope<TypeLibDto>.ForItems(SchemaVersion, "typelibs", GetSourceDescription(request), items));
        }
        else
        {
            HumanRenderer.RenderTypeLibs(items);
        }
        return ExitSuccess;
    }

    private static int ExecuteRuntimeClasses(CliRequest request, COMRegistry registry)
    {
        List<RuntimeClassDto> items = registry.RuntimeClasses.Values
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Take(request.Limit)
            .Select(DtoMapper.MapRuntimeClass)
            .ToList();

        if (request.Json)
        {
            JsonWriter.Write(JsonEnvelope<RuntimeClassDto>.ForItems(SchemaVersion, "runtime-classes", GetSourceDescription(request), items));
        }
        else
        {
            HumanRenderer.RenderRuntimeClasses(items);
        }
        return ExitSuccess;
    }

    private static int ExecuteDiff(CliRequest request)
    {
        if (request.Arguments.Count != 2)
        {
            throw new CliException("diff requires <left> and <right> database paths.");
        }

        COMRegistry left = COMRegistry.Load(Path.GetFullPath(request.Arguments[0]));
        COMRegistry right = COMRegistry.Load(Path.GetFullPath(request.Arguments[1]));
        COMRegistry diff = COMRegistry.Diff(left, right, COMRegistryDiffMode.LeftOnly, new QuietProgress());
        OverviewDto overview = DtoMapper.MapOverview(diff, "diff");

        if (request.Json)
        {
            JsonWriter.Write(new JsonEnvelope<OverviewDto>
            {
                SchemaVersion = SchemaVersion,
                Command = "diff",
                Source = "diff",
                Count = 1,
                Item = overview
            });
        }
        else
        {
            HumanRenderer.RenderOverview(overview);
        }
        return ExitSuccess;
    }

    private static void RunGui(CliRequest request)
    {
        List<string> args = new();
        if (!string.IsNullOrWhiteSpace(request.DatabasePath))
        {
            args.Add("--in");
            args.Add(Path.GetFullPath(request.DatabasePath));
        }
        EntryPoint.Run(args.ToArray());
    }

    private static COMRegistry LoadRegistry(CliRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.DatabasePath))
        {
            return COMRegistry.Load(Path.GetFullPath(request.DatabasePath), new QuietProgress());
        }

        return COMRegistry.Load(request.Mode, progress: new QuietProgress());
    }

    private static string TryFormatSourceCode(COMRegistry registry, COMInterfaceEntry entry)
    {
        try
        {
            COMSourceCodeBuilder builder = new(registry)
            {
                OutputType = COMSourceCodeBuilderType.Idl
            };
            builder.AppendObject(entry, true);
            return builder.ToString();
        }
        catch (Exception ex)
        {
            return $"ERROR: {ex.Message}";
        }
    }

    private static string RequireSingleArgument(CliRequest request, string name)
    {
        if (request.Arguments.Count != 1)
        {
            throw new CliException($"{request.Command} requires <{name}>.");
        }
        return request.Arguments[0];
    }

    private static COMCLSIDEntry ResolveClass(COMRegistry registry, string value)
    {
        if (Guid.TryParse(value, out Guid clsid))
        {
            return registry.Clsids.TryGetValue(clsid, out COMCLSIDEntry clsidEntry) ? clsidEntry : null;
        }

        COMProgIDEntry progId = registry.Progids.TryGetValue(value, out COMProgIDEntry direct) ? direct : null;
        if (progId is null)
        {
            progId = registry.Progids.Values.FirstOrDefault(p =>
                p.ProgID.Equals(value, StringComparison.OrdinalIgnoreCase));
        }
        return progId?.ClassEntry;
    }

    private static COMInterfaceEntry ResolveInterface(COMRegistry registry, string value)
    {
        if (Guid.TryParse(value, out Guid iid))
        {
            return registry.Interfaces.TryGetValue(iid, out COMInterfaceEntry iidEntry) ? iidEntry : null;
        }

        return registry.Interfaces.Values.FirstOrDefault(i =>
            i.Name.Equals(value, StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<T> ApplyTextFilter<T>(IEnumerable<T> query, string filter, Func<T, IEnumerable<string>> fields)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return query;
        }

        return query.Where(item => fields(item)
            .Where(v => v is not null)
            .Any(v => v.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0));
    }

    private static IEnumerable<T> ApplySourceFilter<T>(IEnumerable<T> query, string source)
        where T : COMRegistryEntry
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return query;
        }

        if (!Enum.TryParse(source, true, out COMRegistryEntrySource parsed))
        {
            throw new CliException($"Invalid source '{source}'.");
        }

        return query.Where(e => e.Source == parsed);
    }

    internal static string FormatGuid(Guid value)
    {
        return value == Guid.Empty ? string.Empty : value.ToString("D").ToLowerInvariant();
    }

    private static string GetSourceDescription(CliRequest request)
    {
        return string.IsNullOrWhiteSpace(request.DatabasePath)
            ? request.Mode.ToString().ToLowerInvariant()
            : Path.GetFullPath(request.DatabasePath);
    }

    private static void ConfigureConsole(CliRequest request)
    {
        if (request.NoColor)
        {
            AnsiConsole.Profile.Capabilities.Ansi = false;
        }
    }

    private static string GetVersion()
    {
        Assembly assembly = typeof(Program).Assembly;
        string version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "unknown";
        return $"comview {version}";
    }

    private sealed class QuietProgress : IProgress<Tuple<string, int>>
    {
        public void Report(Tuple<string, int> value)
        {
        }
    }
}

internal sealed class CliRequest
{
    public string Command { get; set; } = "overview";
    public bool Json { get; set; }
    public bool NoColor { get; set; }
    public bool ShowVersion { get; set; }
    public bool ShowHelp { get; set; }
    public COMRegistryMode Mode { get; set; } = COMRegistryMode.Merged;
    public string DatabasePath { get; set; }
    public int Limit { get; set; } = 50;
    public string Filter { get; set; }
    public string ServerType { get; set; }
    public bool ElevatedOnly { get; set; }
    public string Source { get; set; }
    public bool ProxyOnly { get; set; }
    public bool IncludeSourceCode { get; set; }
    public List<string> Arguments { get; } = new();
}

internal static class CliParser
{
    private static readonly HashSet<string> Commands = new(StringComparer.OrdinalIgnoreCase)
    {
        "overview",
        "classes",
        "class",
        "interfaces",
        "interface",
        "appids",
        "typelibs",
        "runtime-classes",
        "save",
        "diff",
        "gui"
    };

    public static CliRequest Parse(string[] args)
    {
        CliRequest request = new();
        List<string> positional = new();

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (!arg.StartsWith("-", StringComparison.Ordinal))
            {
                positional.Add(arg);
                continue;
            }

            switch (arg)
            {
                case "--json":
                    request.Json = true;
                    break;
                case "--no-color":
                    request.NoColor = true;
                    break;
                case "--version":
                    request.ShowVersion = true;
                    break;
                case "-h":
                case "--help":
                    request.ShowHelp = true;
                    break;
                case "--elevated":
                    request.ElevatedOnly = true;
                    break;
                case "--proxy":
                    request.ProxyOnly = true;
                    break;
                case "--source-code":
                    request.IncludeSourceCode = true;
                    break;
                case "--mode":
                    request.Mode = ParseMode(Next(args, ref i, "--mode"));
                    break;
                case "--db":
                    request.DatabasePath = Next(args, ref i, "--db");
                    break;
                case "--limit":
                    request.Limit = ParseLimit(Next(args, ref i, "--limit"));
                    break;
                case "--filter":
                    request.Filter = Next(args, ref i, "--filter");
                    break;
                case "--server-type":
                    request.ServerType = Next(args, ref i, "--server-type");
                    break;
                case "--source":
                    request.Source = Next(args, ref i, "--source");
                    break;
                default:
                    if (arg.StartsWith("--mode=", StringComparison.Ordinal))
                    {
                        request.Mode = ParseMode(arg.Substring("--mode=".Length));
                    }
                    else if (arg.StartsWith("--db=", StringComparison.Ordinal))
                    {
                        request.DatabasePath = arg.Substring("--db=".Length);
                    }
                    else if (arg.StartsWith("--limit=", StringComparison.Ordinal))
                    {
                        request.Limit = ParseLimit(arg.Substring("--limit=".Length));
                    }
                    else if (arg.StartsWith("--filter=", StringComparison.Ordinal))
                    {
                        request.Filter = arg.Substring("--filter=".Length);
                    }
                    else if (arg.StartsWith("--server-type=", StringComparison.Ordinal))
                    {
                        request.ServerType = arg.Substring("--server-type=".Length);
                    }
                    else if (arg.StartsWith("--source=", StringComparison.Ordinal))
                    {
                        request.Source = arg.Substring("--source=".Length);
                    }
                    else
                    {
                        throw new CliException($"Unknown option '{arg}'.");
                    }
                    break;
            }
        }

        if (positional.Count > 0 && Commands.Contains(positional[0]))
        {
            request.Command = positional[0].ToLowerInvariant();
            request.Arguments.AddRange(positional.Skip(1));
        }
        else
        {
            request.Arguments.AddRange(positional);
        }

        if (request.Limit <= 0)
        {
            throw new CliException("--limit must be greater than zero.");
        }

        return request;
    }

    private static string Next(string[] args, ref int index, string option)
    {
        if (index + 1 >= args.Length)
        {
            throw new CliException($"{option} requires a value.");
        }
        return args[++index];
    }

    private static int ParseLimit(string value)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int limit))
        {
            throw new CliException("--limit requires an integer.");
        }
        return limit;
    }

    private static COMRegistryMode ParseMode(string value)
    {
        return value.ToLowerInvariant() switch
        {
            "merged" => COMRegistryMode.Merged,
            "machine" => COMRegistryMode.MachineOnly,
            "machineonly" => COMRegistryMode.MachineOnly,
            "user" => COMRegistryMode.UserOnly,
            "useronly" => COMRegistryMode.UserOnly,
            _ => throw new CliException($"Invalid mode '{value}'.")
        };
    }
}

internal static class HelpText
{
    public static string Get(string command)
    {
        return @"ComView - AI-friendly OleViewDotNet CLI

Usage:
  comview [options]
  comview classes [options]
  comview class <clsid-or-progid> [options]
  comview interfaces [options]
  comview interface <iid-or-name> [--source-code] [options]
  comview appids [options]
  comview typelibs [options]
  comview runtime-classes [options]
  comview save <path> [options]
  comview diff <left.db> <right.db> [options]
  comview gui [--db <path>]

Global options:
  --json                 Write stable JSON to stdout.
  --mode <mode>          merged, machine, or user. Default: merged.
  --db <path>            Load an existing OleViewDotNet database file.
  --limit <n>            Maximum rows for list commands. Default: 50.
  --no-color             Disable ANSI color for human output.
  --version              Print version.
  -h, --help             Print help.

Filters:
  --filter <text>        Text filter for classes/interfaces.
  --server-type <type>   Class server type, e.g. InProcServer32 or LocalServer32.
  --elevated             Only classes with elevation metadata.
  --source <source>      Unknown, LocalMachine, User, Packaged, ActCtx, Metadata, or Builtin.
  --proxy                Only interfaces with a proxy CLSID.
";
    }
}

internal static class DtoMapper
{
    public static OverviewDto MapOverview(COMRegistry registry, string source)
    {
        return new OverviewDto
        {
            Source = source,
            CreatedDate = registry.CreatedDate,
            CreatedMachine = registry.CreatedMachine,
            CreatedUser = registry.CreatedUser,
            LoadingMode = registry.LoadingMode.ToString(),
            Architecture = registry.Architecture.ToString(),
            Is64Bit = registry.SixtyFourBit,
            Counts = new OverviewCountsDto
            {
                Classes = registry.Clsids.Count,
                Interfaces = registry.Interfaces.Count,
                ProgIds = registry.Progids.Count,
                AppIds = registry.AppIDs.Count,
                TypeLibs = registry.Typelibs.Count,
                RuntimeClasses = registry.RuntimeClasses.Count,
                RuntimeServers = registry.RuntimeServers.Count,
                Categories = registry.ImplementedCategories.Count,
                MimeTypes = registry.MimeTypes.Count()
            }
        };
    }

    public static ClassDto MapClassSummary(COMCLSIDEntry entry)
    {
        return new ClassDto
        {
            Clsid = Program.FormatGuid(entry.Clsid),
            Name = entry.Name,
            DefaultServer = entry.DefaultServer,
            DefaultServerType = entry.DefaultServerType.ToString(),
            ThreadingModel = entry.DefaultThreadingModel.ToString(),
            AppId = Program.FormatGuid(entry.AppID),
            TypeLib = Program.FormatGuid(entry.TypeLib),
            CanElevate = entry.CanElevate,
            AutoElevation = entry.AutoElevation,
            ActivatableFromApp = entry.ActivatableFromApp,
            TrustedMarshaller = entry.TrustedMarshaller,
            Source = entry.Source.ToString(),
            PackageId = entry.PackageId,
            ProgIds = entry.ProgIds.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList()
        };
    }

    public static ClassDetailDto MapClassDetail(COMCLSIDEntry entry)
    {
        ClassDto summary = MapClassSummary(entry);
        return new ClassDetailDto
        {
            Clsid = summary.Clsid,
            Name = summary.Name,
            DefaultServer = summary.DefaultServer,
            DefaultServerType = summary.DefaultServerType,
            ThreadingModel = summary.ThreadingModel,
            AppId = summary.AppId,
            TypeLib = summary.TypeLib,
            CanElevate = summary.CanElevate,
            AutoElevation = summary.AutoElevation,
            ActivatableFromApp = summary.ActivatableFromApp,
            TrustedMarshaller = summary.TrustedMarshaller,
            Source = summary.Source,
            PackageId = summary.PackageId,
            ProgIds = summary.ProgIds,
            TreatAs = Program.FormatGuid(entry.TreatAs),
            DefaultCommandLine = entry.DefaultCmdLine,
            Categories = entry.Categories.Select(Program.FormatGuid).ToList(),
            SafeForScripting = entry.SafeForScripting,
            SafeForInitializing = entry.SafeForInitializing,
            HasLaunchPermission = entry.HasLaunchPermission,
            HasAccessPermission = entry.HasAccessPermission,
            RunAs = entry.RunAs,
            Servers = entry.Servers.Values.OrderBy(s => s.ServerType.ToString()).Select(MapServer).ToList()
        };
    }

    public static InterfaceDto MapInterface(COMInterfaceEntry entry)
    {
        return new InterfaceDto
        {
            Iid = Program.FormatGuid(entry.Iid),
            Name = entry.Name,
            Base = entry.Base,
            NumMethods = entry.NumMethods,
            ProxyClsid = Program.FormatGuid(entry.ProxyClsid),
            TypeLib = Program.FormatGuid(entry.TypeLib),
            TypeLibVersion = entry.TypeLibVersion,
            HasProxy = entry.HasProxy,
            IsAutomationProxy = entry.IsAutomationProxy,
            IsWinRtType = entry.IsWinRTType,
            RuntimeTypeName = entry.RuntimeTypeName,
            Source = entry.Source.ToString()
        };
    }

    public static InterfaceDetailDto MapInterfaceDetail(COMInterfaceEntry entry)
    {
        InterfaceDto summary = MapInterface(entry);
        return new InterfaceDetailDto
        {
            Iid = summary.Iid,
            Name = summary.Name,
            Base = summary.Base,
            NumMethods = summary.NumMethods,
            ProxyClsid = summary.ProxyClsid,
            TypeLib = summary.TypeLib,
            TypeLibVersion = summary.TypeLibVersion,
            HasProxy = summary.HasProxy,
            IsAutomationProxy = summary.IsAutomationProxy,
            IsWinRtType = summary.IsWinRtType,
            RuntimeTypeName = summary.RuntimeTypeName,
            Source = summary.Source
        };
    }

    public static AppIdDto MapAppId(COMAppIDEntry entry)
    {
        return new AppIdDto
        {
            AppId = Program.FormatGuid(entry.AppId),
            Name = entry.Name,
            DllSurrogate = entry.DllSurrogate,
            RunAs = entry.RunAs,
            HasRunAs = entry.HasRunAs,
            IsService = entry.IsService,
            ServiceName = entry.ServiceName,
            HasLaunchPermission = entry.HasLaunchPermission,
            HasAccessPermission = entry.HasAccessPermission,
            Source = entry.Source.ToString()
        };
    }

    public static TypeLibDto MapTypeLib(COMTypeLibEntry entry)
    {
        return new TypeLibDto
        {
            TypeLib = Program.FormatGuid(entry.TypelibId),
            Name = entry.Name,
            Source = entry.Source.ToString(),
            Versions = entry.Versions
                .OrderBy(v => v.Version, StringComparer.OrdinalIgnoreCase)
                .Select(v => new TypeLibVersionDto
                {
                    Version = v.Version,
                    Name = v.Name,
                    Locale = v.Locale,
                    Win32Path = v.Win32Path,
                    Win64Path = v.Win64Path,
                    NativePath = v.NativePath,
                    Source = v.Source.ToString()
                })
                .ToList()
        };
    }

    public static RuntimeClassDto MapRuntimeClass(COMRuntimeClassEntry entry)
    {
        return new RuntimeClassDto
        {
            Name = entry.Name,
            Clsid = Program.FormatGuid(entry.Clsid),
            DllPath = entry.DllPath,
            Server = entry.Server,
            PackageId = entry.PackageId,
            ActivationType = entry.ActivationType.ToString(),
            TrustLevel = entry.TrustLevel.ToString(),
            Threading = entry.Threading.ToString(),
            ActivateInSharedBroker = entry.ActivateInSharedBroker,
            HasPermission = entry.HasPermission,
            Source = entry.Source.ToString()
        };
    }

    private static ServerDto MapServer(COMCLSIDServerEntry entry)
    {
        return new ServerDto
        {
            ServerType = entry.ServerType.ToString(),
            Server = entry.Server,
            CommandLine = entry.CommandLine,
            ThreadingModel = entry.ThreadingModel.ToString(),
            RawServer = entry.RawServer,
            HasDotNet = entry.HasDotNet,
            DotNetClassName = entry.DotNet?.ClassName,
            DotNetAssemblyName = entry.DotNet?.AssemblyName
        };
    }
}

internal static class HumanRenderer
{
    public static void RenderOverview(OverviewDto overview)
    {
        Table table = new();
        table.Title = new TableTitle("COM Database");
        table.AddColumn("Field");
        table.AddColumn("Value");
        AddRow(table, "source", overview.Source);
        AddRow(table, "mode", overview.LoadingMode);
        AddRow(table, "architecture", overview.Architecture);
        AddRow(table, "created", overview.CreatedDate);
        AddRow(table, "machine", overview.CreatedMachine);
        AddRow(table, "classes", overview.Counts.Classes.ToString(CultureInfo.InvariantCulture));
        AddRow(table, "interfaces", overview.Counts.Interfaces.ToString(CultureInfo.InvariantCulture));
        AddRow(table, "progids", overview.Counts.ProgIds.ToString(CultureInfo.InvariantCulture));
        AddRow(table, "appids", overview.Counts.AppIds.ToString(CultureInfo.InvariantCulture));
        AddRow(table, "typelibs", overview.Counts.TypeLibs.ToString(CultureInfo.InvariantCulture));
        AddRow(table, "runtime classes", overview.Counts.RuntimeClasses.ToString(CultureInfo.InvariantCulture));
        AnsiConsole.Write(table);
    }

    public static void RenderClasses(IReadOnlyList<ClassDto> classes)
    {
        Table table = BasicTable("CLSID", "Name", "ServerType", "Server", "Elevated");
        foreach (ClassDto item in classes)
        {
            AddRow(table, item.Clsid, item.Name, item.DefaultServerType, item.DefaultServer, item.CanElevate ? "yes" : "");
        }
        AnsiConsole.Write(table);
    }

    public static void RenderClass(ClassDetailDto item)
    {
        Table table = BasicTable("Field", "Value");
        AddRow(table, "clsid", item.Clsid);
        AddRow(table, "name", item.Name);
        AddRow(table, "progids", string.Join(", ", item.ProgIds));
        AddRow(table, "server", item.DefaultServer);
        AddRow(table, "command line", item.DefaultCommandLine);
        AddRow(table, "server type", item.DefaultServerType);
        AddRow(table, "threading", item.ThreadingModel);
        AddRow(table, "appid", item.AppId);
        AddRow(table, "typelib", item.TypeLib);
        AddRow(table, "source", item.Source);
        AddRow(table, "can elevate", item.CanElevate ? "yes" : "no");
        AddRow(table, "auto elevation", item.AutoElevation ? "yes" : "no");
        AddRow(table, "package", item.PackageId);
        AnsiConsole.Write(table);

        if (item.Servers.Count > 0)
        {
            Table servers = BasicTable("Type", "Path", "CommandLine", "Threading");
            foreach (ServerDto server in item.Servers)
            {
                AddRow(servers, server.ServerType, server.Server, server.CommandLine, server.ThreadingModel);
            }
            AnsiConsole.Write(servers);
        }
    }

    public static void RenderInterfaces(IReadOnlyList<InterfaceDto> interfaces)
    {
        Table table = BasicTable("IID", "Name", "Base", "Methods", "Proxy");
        foreach (InterfaceDto item in interfaces)
        {
            AddRow(table, item.Iid, item.Name, item.Base, item.NumMethods.ToString(CultureInfo.InvariantCulture), item.ProxyClsid);
        }
        AnsiConsole.Write(table);
    }

    public static void RenderInterface(InterfaceDetailDto item)
    {
        Table table = BasicTable("Field", "Value");
        AddRow(table, "iid", item.Iid);
        AddRow(table, "name", item.Name);
        AddRow(table, "base", item.Base);
        AddRow(table, "methods", item.NumMethods.ToString(CultureInfo.InvariantCulture));
        AddRow(table, "proxy clsid", item.ProxyClsid);
        AddRow(table, "typelib", item.TypeLib);
        AddRow(table, "typelib version", item.TypeLibVersion);
        AddRow(table, "runtime type", item.RuntimeTypeName);
        AddRow(table, "source", item.Source);
        AnsiConsole.Write(table);

        if (!string.IsNullOrWhiteSpace(item.SourceCode))
        {
            AnsiConsole.Write(new Panel(item.SourceCode).Header("Source Code").Expand());
        }
    }

    public static void RenderAppIds(IReadOnlyList<AppIdDto> appIds)
    {
        Table table = BasicTable("AppID", "Name", "RunAs", "Service", "Source");
        foreach (AppIdDto item in appIds)
        {
            AddRow(table, item.AppId, item.Name, item.RunAs, item.ServiceName, item.Source);
        }
        AnsiConsole.Write(table);
    }

    public static void RenderTypeLibs(IReadOnlyList<TypeLibDto> typeLibs)
    {
        Table table = BasicTable("TypeLib", "Name", "Versions", "Source");
        foreach (TypeLibDto item in typeLibs)
        {
            AddRow(table, item.TypeLib, item.Name, item.Versions.Count.ToString(CultureInfo.InvariantCulture), item.Source);
        }
        AnsiConsole.Write(table);
    }

    public static void RenderRuntimeClasses(IReadOnlyList<RuntimeClassDto> runtimeClasses)
    {
        Table table = BasicTable("Name", "CLSID", "Server", "Dll", "Package");
        foreach (RuntimeClassDto item in runtimeClasses)
        {
            AddRow(table, item.Name, item.Clsid, item.Server, item.DllPath, item.PackageId);
        }
        AnsiConsole.Write(table);
    }

    private static Table BasicTable(params string[] columns)
    {
        Table table = new();
        table.Border = TableBorder.Rounded;
        foreach (string column in columns)
        {
            table.AddColumn(column);
        }
        return table;
    }

    private static void AddRow(Table table, params string[] values)
    {
        table.AddRow(values.Select(v => Markup.Escape(v ?? string.Empty)).ToArray());
    }
}

internal static class JsonWriter
{
    private static readonly JsonSerializerSettings Settings = new()
    {
        NullValueHandling = NullValueHandling.Ignore,
        Formatting = Formatting.Indented
    };

    public static void Write(object value)
    {
        Console.Out.WriteLine(JsonConvert.SerializeObject(value, Settings));
    }
}

internal sealed class JsonEnvelope<T>
{
    [JsonProperty("schemaVersion")]
    public string SchemaVersion { get; set; }

    [JsonProperty("command")]
    public string Command { get; set; }

    [JsonProperty("source")]
    public string Source { get; set; }

    [JsonProperty("count")]
    public int Count { get; set; }

    [JsonProperty("items")]
    public IReadOnlyList<T> Items { get; set; }

    [JsonProperty("item")]
    public T Item { get; set; }

    [JsonProperty("errors")]
    public IReadOnlyList<string> Errors { get; set; } = Array.Empty<string>();

    public static JsonEnvelope<T> ForItems(string schemaVersion, string command, string source, IReadOnlyList<T> items)
    {
        return new JsonEnvelope<T>
        {
            SchemaVersion = schemaVersion,
            Command = command,
            Source = source,
            Count = items.Count,
            Items = items
        };
    }

    public static JsonEnvelope<T> ForItem(string schemaVersion, string command, string source, T item)
    {
        return new JsonEnvelope<T>
        {
            SchemaVersion = schemaVersion,
            Command = command,
            Source = source,
            Count = item is null ? 0 : 1,
            Item = item
        };
    }
}

internal sealed class OverviewDto
{
    [JsonProperty("source")]
    public string Source { get; set; }

    [JsonProperty("createdDate")]
    public string CreatedDate { get; set; }

    [JsonProperty("createdMachine")]
    public string CreatedMachine { get; set; }

    [JsonProperty("createdUser")]
    public string CreatedUser { get; set; }

    [JsonProperty("loadingMode")]
    public string LoadingMode { get; set; }

    [JsonProperty("architecture")]
    public string Architecture { get; set; }

    [JsonProperty("is64Bit")]
    public bool Is64Bit { get; set; }

    [JsonProperty("counts")]
    public OverviewCountsDto Counts { get; set; }
}

internal sealed class OverviewCountsDto
{
    [JsonProperty("classes")]
    public int Classes { get; set; }

    [JsonProperty("interfaces")]
    public int Interfaces { get; set; }

    [JsonProperty("progIds")]
    public int ProgIds { get; set; }

    [JsonProperty("appIds")]
    public int AppIds { get; set; }

    [JsonProperty("typeLibs")]
    public int TypeLibs { get; set; }

    [JsonProperty("runtimeClasses")]
    public int RuntimeClasses { get; set; }

    [JsonProperty("runtimeServers")]
    public int RuntimeServers { get; set; }

    [JsonProperty("categories")]
    public int Categories { get; set; }

    [JsonProperty("mimeTypes")]
    public int MimeTypes { get; set; }
}

internal class ClassDto
{
    [JsonProperty("clsid")]
    public string Clsid { get; set; }

    [JsonProperty("name")]
    public string Name { get; set; }

    [JsonProperty("defaultServer")]
    public string DefaultServer { get; set; }

    [JsonProperty("defaultServerType")]
    public string DefaultServerType { get; set; }

    [JsonProperty("threadingModel")]
    public string ThreadingModel { get; set; }

    [JsonProperty("appId")]
    public string AppId { get; set; }

    [JsonProperty("typeLib")]
    public string TypeLib { get; set; }

    [JsonProperty("canElevate")]
    public bool CanElevate { get; set; }

    [JsonProperty("autoElevation")]
    public bool AutoElevation { get; set; }

    [JsonProperty("activatableFromApp")]
    public bool ActivatableFromApp { get; set; }

    [JsonProperty("trustedMarshaller")]
    public bool TrustedMarshaller { get; set; }

    [JsonProperty("source")]
    public string Source { get; set; }

    [JsonProperty("packageId")]
    public string PackageId { get; set; }

    [JsonProperty("progIds")]
    public List<string> ProgIds { get; set; } = new();
}

internal sealed class ClassDetailDto : ClassDto
{
    [JsonProperty("treatAs")]
    public string TreatAs { get; set; }

    [JsonProperty("defaultCommandLine")]
    public string DefaultCommandLine { get; set; }

    [JsonProperty("categories")]
    public List<string> Categories { get; set; } = new();

    [JsonProperty("safeForScripting")]
    public bool SafeForScripting { get; set; }

    [JsonProperty("safeForInitializing")]
    public bool SafeForInitializing { get; set; }

    [JsonProperty("hasLaunchPermission")]
    public bool HasLaunchPermission { get; set; }

    [JsonProperty("hasAccessPermission")]
    public bool HasAccessPermission { get; set; }

    [JsonProperty("runAs")]
    public string RunAs { get; set; }

    [JsonProperty("servers")]
    public List<ServerDto> Servers { get; set; } = new();
}

internal sealed class ServerDto
{
    [JsonProperty("serverType")]
    public string ServerType { get; set; }

    [JsonProperty("server")]
    public string Server { get; set; }

    [JsonProperty("commandLine")]
    public string CommandLine { get; set; }

    [JsonProperty("threadingModel")]
    public string ThreadingModel { get; set; }

    [JsonProperty("rawServer")]
    public string RawServer { get; set; }

    [JsonProperty("hasDotNet")]
    public bool HasDotNet { get; set; }

    [JsonProperty("dotNetClassName")]
    public string DotNetClassName { get; set; }

    [JsonProperty("dotNetAssemblyName")]
    public string DotNetAssemblyName { get; set; }
}

internal class InterfaceDto
{
    [JsonProperty("iid")]
    public string Iid { get; set; }

    [JsonProperty("name")]
    public string Name { get; set; }

    [JsonProperty("base")]
    public string Base { get; set; }

    [JsonProperty("numMethods")]
    public int NumMethods { get; set; }

    [JsonProperty("proxyClsid")]
    public string ProxyClsid { get; set; }

    [JsonProperty("typeLib")]
    public string TypeLib { get; set; }

    [JsonProperty("typeLibVersion")]
    public string TypeLibVersion { get; set; }

    [JsonProperty("hasProxy")]
    public bool HasProxy { get; set; }

    [JsonProperty("isAutomationProxy")]
    public bool IsAutomationProxy { get; set; }

    [JsonProperty("isWinRtType")]
    public bool IsWinRtType { get; set; }

    [JsonProperty("runtimeTypeName")]
    public string RuntimeTypeName { get; set; }

    [JsonProperty("source")]
    public string Source { get; set; }
}

internal sealed class InterfaceDetailDto : InterfaceDto
{
    [JsonProperty("sourceCode")]
    public string SourceCode { get; set; }
}

internal sealed class AppIdDto
{
    [JsonProperty("appId")]
    public string AppId { get; set; }

    [JsonProperty("name")]
    public string Name { get; set; }

    [JsonProperty("dllSurrogate")]
    public string DllSurrogate { get; set; }

    [JsonProperty("runAs")]
    public string RunAs { get; set; }

    [JsonProperty("hasRunAs")]
    public bool HasRunAs { get; set; }

    [JsonProperty("isService")]
    public bool IsService { get; set; }

    [JsonProperty("serviceName")]
    public string ServiceName { get; set; }

    [JsonProperty("hasLaunchPermission")]
    public bool HasLaunchPermission { get; set; }

    [JsonProperty("hasAccessPermission")]
    public bool HasAccessPermission { get; set; }

    [JsonProperty("source")]
    public string Source { get; set; }
}

internal sealed class TypeLibDto
{
    [JsonProperty("typeLib")]
    public string TypeLib { get; set; }

    [JsonProperty("name")]
    public string Name { get; set; }

    [JsonProperty("source")]
    public string Source { get; set; }

    [JsonProperty("versions")]
    public List<TypeLibVersionDto> Versions { get; set; } = new();
}

internal sealed class TypeLibVersionDto
{
    [JsonProperty("version")]
    public string Version { get; set; }

    [JsonProperty("name")]
    public string Name { get; set; }

    [JsonProperty("locale")]
    public int Locale { get; set; }

    [JsonProperty("win32Path")]
    public string Win32Path { get; set; }

    [JsonProperty("win64Path")]
    public string Win64Path { get; set; }

    [JsonProperty("nativePath")]
    public string NativePath { get; set; }

    [JsonProperty("source")]
    public string Source { get; set; }
}

internal sealed class RuntimeClassDto
{
    [JsonProperty("name")]
    public string Name { get; set; }

    [JsonProperty("clsid")]
    public string Clsid { get; set; }

    [JsonProperty("dllPath")]
    public string DllPath { get; set; }

    [JsonProperty("server")]
    public string Server { get; set; }

    [JsonProperty("packageId")]
    public string PackageId { get; set; }

    [JsonProperty("activationType")]
    public string ActivationType { get; set; }

    [JsonProperty("trustLevel")]
    public string TrustLevel { get; set; }

    [JsonProperty("threading")]
    public string Threading { get; set; }

    [JsonProperty("activateInSharedBroker")]
    public bool ActivateInSharedBroker { get; set; }

    [JsonProperty("hasPermission")]
    public bool HasPermission { get; set; }

    [JsonProperty("source")]
    public string Source { get; set; }
}

internal sealed class CliException : Exception
{
    public CliException(string message)
        : base(message)
    {
    }
}

internal sealed class ItemNotFoundException : Exception
{
    public ItemNotFoundException(string message)
        : base(message)
    {
    }
}
