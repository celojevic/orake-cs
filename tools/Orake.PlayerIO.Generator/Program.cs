// Writes the generated sources of the Player.IO room (src/Orake.PlayerIO/Generated) from the .NET 8 game server:
//
//   WorldServices.g.cs  the service graph of GameServerSetup.AddGameServer as plain constructor calls, because a
//                       room can't use dependency injection (the Player.IO code checker rejects reflection).
//   Activator.g.cs      System.Activator.CreateInstance<T>() for every type the shared code constructs as `new T()`,
//                       which the compiler turns into an Activator call that the checker rejects.
//
//   ContentArchiveData.g.cs  (with `content <data folder>`) the game content packed into the room, read-only; not
//                       committed, as the game data isn't in the repository.
//
// Run after adding a service, a constructor parameter, or a `new T()` with a new T:
//   dotnet run --project tools/Orake.PlayerIO.Generator
// and to pack the content of a data folder:
//   dotnet run --project tools/Orake.PlayerIO.Generator -- content data-local/Data

using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orake.GameServer;
using Orake.GameServer.Features;
using Orake.GameServer.Networking;

var repo = FindRepoRoot();
var output = Path.Combine(repo, "src", "Orake.PlayerIO", "Generated");
Directory.CreateDirectory(output);

if (args is ["content", var dataDirectory])
{
    var archive = ContentPacker.Pack(dataDirectory);
    File.WriteAllText(Path.Combine(output, "ContentArchiveData.g.cs"), ContentPacker.Source(archive));
    Console.WriteLine($"Packed the game content into {archive.Length / 1024} KB");
    return;
}

var services = new ServiceCollection().AddGameServer();
File.WriteAllText(Path.Combine(output, "WorldServices.g.cs"), Composition.Generate(services));

var assemblies = new[] { typeof(Orake.Common.Game.GameConstants).Assembly, typeof(Orake.Storage.LegacyFiles.LegacyFileLayout).Assembly, typeof(GameLoop).Assembly };
File.WriteAllText(Path.Combine(output, "Activator.g.cs"), ActivatorTypes.Generate(assemblies));
Console.WriteLine($"Wrote {output}");

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Orake.sln")))
    {
        dir = dir.Parent;
    }

    return dir?.FullName ?? throw new InvalidOperationException("Run from inside the repository.");
}

internal static class Composition
{
    /// <summary>Host classes the room replaces, with the room's constructor parameters.</summary>
    private static readonly Dictionary<string, string[]> Substitutes = new()
    {
        ["Orake.GameServer.GameLoop"] = ["ILogger<Orake.GameServer.GameLoop>"],
        ["Orake.GameServer.MainServerLink"] = ["Orake.GameServer.Networking.ClientSessions", "Orake.Common.Storage.IRedeemCodeStore", "ILogger<Orake.GameServer.MainServerLink>"],
    };

    /// <summary>Services the server builds with a factory, written out by hand.</summary>
    private static readonly Dictionary<string, string> Factories = new()
    {
        ["Orake.Storage.LegacyFiles.LegacyFileLayout"] = "_layout",
        ["Orake.GameServer.Networking.ClientSessions"] = "new global::Orake.GameServer.Networking.ClientSessions(_options.Value.MaxPlayers)",
        ["Orake.Common.Auth.IAuthenticator"] = "new global::Orake.Storage.LegacyFiles.LegacyAuthenticator(AccountStore)",
        ["Orake.Common.Storage.IRedeemCodeStore"] = "new global::Orake.Storage.LegacyFiles.LegacyFileRedeemCodeStore(_layout, global::Orake.PlayerIO.Host.WorldRoomOptions.RedeemCodeCapacity)",
    };

    /// <summary>Server parts with no place in a room.</summary>
    private static readonly HashSet<string> Skipped =
    [
        "Orake.GameServer.Networking.WebSocketListener",
        "Orake.GameServer.Operator.LogSwitchFilters",
        "Orake.GameServer.World.PendingSavesDrain",
    ];

    public static string Generate(IServiceCollection services)
    {
        var properties = new List<(string Name, string Type, string Expression)>();
        var features = new List<string>();
        var tickers = new List<string>();
        var hosted = new List<string>();
        var named = new Dictionary<Type, string>
        {
            // Claimed by the main server in the socket build; the room claims codes itself.
            [typeof(Orake.Common.Storage.IRedeemCodeStore)] = "RedeemCodeStore",
        };

        foreach (var descriptor in services)
        {
            var service = descriptor.ServiceType;
            if (service == typeof(IHostedService))
            {
                if (descriptor.ImplementationType is { } hostedType && !Skipped.Contains(hostedType.FullName!))
                {
                    hosted.Add(Name(hostedType));
                    named.TryAdd(hostedType, Name(hostedType));
                }

                continue;
            }

            if (service.FullName!.StartsWith("Microsoft.Extensions.Options.IConfigureOptions", StringComparison.Ordinal))
            {
                continue;
            }

            if (service == typeof(IGameFeature) || service == typeof(IGameTicker))
            {
                // AddFeature<T>/AddTicker<T> forward to the T registration through a generic lambda.
                var target = descriptor.ImplementationFactory!.Method.DeclaringType!.GetGenericArguments().Single();
                (service == typeof(IGameFeature) ? features : tickers).Add(Name(target));
                continue;
            }

            if (service.ContainsGenericParameters || Skipped.Contains(service.FullName!))
            {
                continue;
            }

            named[service] = Name(service);
            var implementation = descriptor.ImplementationType;
            if (implementation is not null && implementation != service)
            {
                named.TryAdd(implementation, Name(service));
            }
        }

        foreach (var (type, name) in named.Where(n => n.Value == Name(n.Key)).OrderBy(n => n.Value))
        {
            var descriptor = services.LastOrDefault(d => d.ServiceType == type);
            var implementation = descriptor?.ImplementationType ?? type;
            string expression;
            if (Factories.TryGetValue(type.FullName!, out var factory))
            {
                expression = factory;
            }
            else
            {
                var parameters = Substitutes.TryGetValue(implementation.FullName!, out var substitute)
                    ? substitute.Select(p => p.StartsWith("ILogger<", StringComparison.Ordinal)
                        ? $"new global::Microsoft.Extensions.Logging.Logger<global::{p[8..^1]}>(_loggers)"
                        : named.First(n => n.Key.FullName == p).Value)
                    : Constructor(implementation).GetParameters().Select(p => ResolveParameter(p.ParameterType, named, implementation));
                expression = $"new {Global(implementation)}({string.Join(", ", parameters)})";
            }

            properties.Add((name, Global(type), expression));
        }

        var text = new StringBuilder();
        text.AppendLine("// <auto-generated> by tools/Orake.PlayerIO.Generator from GameServerSetup.AddGameServer. Do not edit. </auto-generated>");
        text.AppendLine("#nullable enable");
        text.AppendLine();
        text.AppendLine("namespace Orake.PlayerIO.Host;");
        text.AppendLine();
        text.AppendLine("/// <summary>The game server's services, each made on first use like the dependency injection container would.</summary>");
        text.AppendLine("public sealed partial class WorldServices");
        text.AppendLine("{");
        foreach (var (name, type, _) in properties)
        {
            text.AppendLine($"    private {type}? _{char.ToLowerInvariant(name[0])}{name[1..]};");
        }

        foreach (var (name, type, expression) in properties)
        {
            text.AppendLine();
            text.AppendLine($"    public {type} {name} => _{char.ToLowerInvariant(name[0])}{name[1..]} ??= {expression};");
        }

        text.AppendLine();
        text.AppendLine("    /// <summary>Packet handler groups, in registration order.</summary>");
        text.AppendLine($"    public global::Orake.GameServer.Features.IGameFeature[] Features => new global::Orake.GameServer.Features.IGameFeature[] {{ {string.Join(", ", features)} }};");
        text.AppendLine();
        text.AppendLine("    /// <summary>Periodic game logic, in registration order.</summary>");
        text.AppendLine($"    public global::Orake.GameServer.IGameTicker[] Tickers => new global::Orake.GameServer.IGameTicker[] {{ {string.Join(", ", tickers)} }};");
        text.AppendLine();
        text.AppendLine("    /// <summary>Startup services of the server, in start order (the room starts the loop, listener and link itself).</summary>");
        text.AppendLine($"    public string[] HostedServices => new[] {{ {string.Join(", ", hosted.Select(h => $"\"{h}\""))} }};");
        text.AppendLine("}");
        return text.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n");
    }

    private static string ResolveParameter(Type parameter, Dictionary<Type, string> named, Type owner)
    {
        if (parameter.IsGenericType && parameter.GetGenericTypeDefinition() == typeof(ILogger<>))
        {
            return $"new global::Microsoft.Extensions.Logging.Logger<{Global(parameter.GetGenericArguments()[0])}>(_loggers)";
        }

        if (parameter == typeof(ILoggerFactory))
        {
            return "_loggers";
        }

        if (parameter == typeof(IOptions<GameServerOptions>))
        {
            return "_options";
        }

        if (parameter == typeof(IHostApplicationLifetime))
        {
            return "_lifetime";
        }

        if (parameter == typeof(IEnumerable<IGameFeature>))
        {
            return "Features";
        }

        if (parameter == typeof(IEnumerable<IGameTicker>))
        {
            return "Tickers";
        }

        if (named.TryGetValue(parameter, out var name))
        {
            return name;
        }

        throw new InvalidOperationException($"{owner.FullName} needs a {parameter.FullName}, which isn't registered.");
    }

    private static ConstructorInfo Constructor(Type type) =>
        type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();

    private static string Name(Type type) => type.IsInterface && type.Name.StartsWith('I') && char.IsUpper(type.Name[1]) ? type.Name[1..] : type.Name;

    internal static string Global(Type type)
    {
        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition().FullName!;
            return $"global::{definition[..definition.IndexOf('`')]}<{string.Join(", ", type.GetGenericArguments().Select(Global))}>";
        }

        return type.IsPrimitive || type == typeof(string) ? type.FullName! : "global::" + type.FullName!.Replace('+', '.');
    }
}

internal static class ActivatorTypes
{
    public static string Generate(IEnumerable<Assembly> assemblies)
    {
        var opcodes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (OpCode)f.GetValue(null)!)
            .ToDictionary(o => (ushort)o.Value);
        var found = new HashSet<Type>();
        foreach (var assembly in assemblies)
        {
            foreach (var type in assembly.GetTypes())
            {
                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                             .Cast<MethodBase>()
                             .Concat(type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)))
                {
                    Scan(method, opcodes, found);
                }
            }
        }

        var types = found.Where(t => !t.IsValueType).OrderBy(t => t.FullName, StringComparer.Ordinal).ToList();
        var text = new StringBuilder();
        text.AppendLine("// <auto-generated> by tools/Orake.PlayerIO.Generator from the `new T()` calls of the shared code. Do not edit. </auto-generated>");
        text.AppendLine("#nullable enable");
        text.AppendLine();
        text.AppendLine("namespace System;");
        text.AppendLine();
        text.AppendLine("/// <summary>");
        text.AppendLine("/// The compiler turns <c>new T()</c> into <c>Activator.CreateInstance&lt;T&gt;()</c>, which the Player.IO checker rejects.");
        text.AppendLine("/// This build's own Activator makes each type the shared code needs without reflection.");
        text.AppendLine("/// </summary>");
        text.AppendLine("public static class Activator");
        text.AppendLine("{");
        text.AppendLine("    public static T CreateInstance<T>()");
        text.AppendLine("    {");
        text.AppendLine("        if (typeof(T).IsValueType)");
        text.AppendLine("        {");
        text.AppendLine("            return default!;");
        text.AppendLine("        }");
        text.AppendLine();
        text.AppendLine("        object? made = Make(typeof(T));");
        text.AppendLine("        return made is null ? throw new NotSupportedException(\"Run tools/Orake.PlayerIO.Generator: no constructor for \" + typeof(T).FullName) : (T)made;");
        text.AppendLine("    }");
        text.AppendLine();
        text.AppendLine("    private static object? Make(Type type)");
        text.AppendLine("    {");
        foreach (var type in types)
        {
            var name = Composition.Global(type);
            text.AppendLine($"        if (type == typeof({name}))");
            text.AppendLine("        {");
            text.AppendLine($"            return new {name}();");
            text.AppendLine("        }");
            text.AppendLine();
        }

        text.AppendLine("        return null;");
        text.AppendLine("    }");
        text.AppendLine("}");
        return text.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n");
    }

    /// <summary>Finds calls and constructions whose generic arguments fill a <c>new()</c>-constrained parameter.</summary>
    private static void Scan(MethodBase method, Dictionary<ushort, OpCode> opcodes, HashSet<Type> found)
    {
        var il = method.GetMethodBody()?.GetILAsByteArray();
        if (il is null)
        {
            return;
        }

        var position = 0;
        while (position < il.Length)
        {
            ushort value = il[position++];
            if (value == 0xFE)
            {
                value = (ushort)(0xFE00 | il[position++]);
            }

            var opcode = opcodes[value];
            var operandSize = opcode.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, position)),
                _ => 4,
            };

            if (opcode.OperandType is OperandType.InlineMethod or OperandType.InlineTok or OperandType.InlineType)
            {
                var token = BitConverter.ToInt32(il, position);
                try
                {
                    var typeArguments = method.DeclaringType?.IsGenericType == true ? method.DeclaringType.GetGenericArguments() : null;
                    var methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
                    var member = method.Module.ResolveMember(token, typeArguments, methodArguments);
                    if (member is MethodBase called)
                    {
                        if (called is MethodInfo { IsGenericMethod: true } generic)
                        {
                            Collect(generic.GetGenericMethodDefinition().GetGenericArguments(), generic.GetGenericArguments(), found);
                        }

                        if (called.DeclaringType is { IsGenericType: true } declaring)
                        {
                            Collect(declaring.GetGenericTypeDefinition().GetGenericArguments(), declaring.GetGenericArguments(), found);
                        }
                    }
                    else if (member is Type { IsGenericType: true } typeToken)
                    {
                        Collect(typeToken.GetGenericTypeDefinition().GetGenericArguments(), typeToken.GetGenericArguments(), found);
                    }
                }
                catch (ArgumentException)
                {
                    // A token from another module's generic context; not one of ours.
                }
            }

            position += operandSize;
        }
    }

    private static void Collect(Type[] parameters, Type[] arguments, HashSet<Type> found)
    {
        for (var i = 0; i < parameters.Length; i++)
        {
            if ((parameters[i].GenericParameterAttributes & GenericParameterAttributes.DefaultConstructorConstraint) != 0
                && !arguments[i].IsGenericParameter && !arguments[i].ContainsGenericParameters)
            {
                found.Add(arguments[i]);
            }
        }
    }
}

/// <summary>Packs the content of a data folder in the format <c>Orake.PlayerIO.Storage.ContentArchive</c> reads.</summary>
internal static class ContentPacker
{
    /// <summary>Content the room reads but players don't change; everything else starts out empty in BigDB.</summary>
    private static readonly string[] Folders = ["animations", "events", "items", "maps", "npcs", "pets", "quests", "recipes", "resources", "shops", "spells"];

    private static readonly string[] RootFiles = ["classes.ini", "data_revision.ini", "switches.ini", "variables.ini", "news.txt"];

    public static byte[] Pack(string dataDirectory)
    {
        var files = Folders
            .Where(f => Directory.Exists(Path.Combine(dataDirectory, f)))
            .SelectMany(f => Directory.GetFiles(Path.Combine(dataDirectory, f)))
            .Concat(RootFiles.Select(f => Path.Combine(dataDirectory, f)).Where(File.Exists))
            .Select(f => (Path: Path.GetRelativePath(dataDirectory, f).Replace('\\', '/').ToLowerInvariant(), Full: f))
            .OrderBy(f => f.Path, StringComparer.Ordinal)
            .ToList();

        var blobs = new MemoryStream();
        var table = new List<(string Path, int Length, int Offset, int Packed)>();
        foreach (var (path, full) in files)
        {
            var data = File.ReadAllBytes(full);
            var packed = new MemoryStream();
            using (var deflate = new System.IO.Compression.DeflateStream(packed, System.IO.Compression.CompressionLevel.SmallestSize, leaveOpen: true))
            {
                deflate.Write(data);
            }

            table.Add((path, data.Length, (int)blobs.Length, (int)packed.Length));
            packed.Position = 0;
            packed.CopyTo(blobs);
        }

        var archive = new MemoryStream();
        using (var writer = new BinaryWriter(archive, Encoding.ASCII, leaveOpen: true))
        {
            writer.Write(table.Count);
            foreach (var (path, length, offset, packed) in table)
            {
                writer.Write((ushort)path.Length);
                writer.Write(Encoding.ASCII.GetBytes(path));
                writer.Write(length);
                writer.Write(offset);
                writer.Write(packed);
            }

            writer.Write(blobs.ToArray());
        }

        return archive.ToArray();
    }

    public static string Source(byte[] archive)
    {
        var text = new StringBuilder(archive.Length * 4 + 1024);
        text.Append("// <auto-generated> by tools/Orake.PlayerIO.Generator from the game's data folder. Do not edit or commit. </auto-generated>\r\n\r\n");
        text.Append("namespace Orake.PlayerIO.Storage;\r\n\r\n");
        text.Append("internal static class ContentArchiveData\r\n{\r\n");
        text.Append("    public static byte[] Bytes() => new byte[]\r\n    {\r\n");
        for (var i = 0; i < archive.Length; i += 64)
        {
            text.Append("        ");
            text.AppendJoin(",", new ArraySegment<byte>(archive, i, Math.Min(64, archive.Length - i)));
            text.Append(",\r\n");
        }

        text.Append("    };\r\n}\r\n");
        return text.ToString();
    }
}
