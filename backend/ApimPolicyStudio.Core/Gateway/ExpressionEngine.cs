using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.Loader;
using ApimPolicyStudio.Core.Gateway.Runtime;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ApimPolicyStudio.Core.Gateway;

public sealed class CompiledExpression
{
    public required string Source { get; init; }
    public bool IsStatementBlock { get; init; }
    public Func<IContext, object?>? Evaluate { get; init; }
    public List<ExpressionDiagnostic> Diagnostics { get; init; } = new();
    public bool Success => Evaluate != null && Diagnostics.All(d => d.Severity != "error");
}

public sealed record ExpressionDiagnostic(string Severity, int Line, int Column, string Message);

/// <summary>
/// Compiles APIM policy expressions (<c>@(...)</c> and <c>@{...}</c>) with Roslyn against the
/// gateway's runtime context types, and enforces the APIM .NET type allow-list so an expression
/// that works locally doesn't get rejected when the publisher pushes it to APIM.
/// </summary>
public sealed class ExpressionEngine
{
    private readonly ConcurrentDictionary<string, CompiledExpression> _cache = new();

    private static readonly string[] Usings =
    {
        "System", "System.Collections.Generic", "System.Linq", "System.Text", "System.Text.RegularExpressions",
        "System.Xml", "System.Xml.Linq", "Newtonsoft.Json", "Newtonsoft.Json.Linq",
        "System.Security.Cryptography", "ApimPolicyStudio.Core.Gateway.Runtime"
    };

    // APIM's documented allow-list for policy expressions (namespaces and individual types).
    private static readonly string[] AllowedNamespacePrefixes =
    {
        "Newtonsoft.Json", "System.Collections.Generic", "System.Text.RegularExpressions", "System.Xml",
        "ApimPolicyStudio.Core.Gateway.Runtime"
    };

    private static readonly HashSet<string> AllowedTypes = new(StringComparer.Ordinal)
    {
        "System.Object", "System.String", "System.Boolean", "System.Byte", "System.SByte", "System.Char",
        "System.Int16", "System.Int32", "System.Int64", "System.UInt16", "System.UInt32", "System.UInt64",
        "System.Single", "System.Double", "System.Decimal", "System.DateTime", "System.DateTimeOffset",
        "System.TimeSpan", "System.Guid", "System.Math", "System.MidpointRounding", "System.Convert",
        "System.Uri", "System.UriBuilder", "System.UriKind", "System.UriPartial", "System.Array", "System.Enum",
        "System.Nullable", "System.Nullable`1", "System.Tuple", "System.ValueTuple", "System.StringComparison",
        "System.StringComparer", "System.StringSplitOptions", "System.Random", "System.Exception",
        "System.FormatException", "System.ArgumentException", "System.InvalidOperationException",
        "System.DateTimeKind", "System.DayOfWeek", "System.IFormatProvider", "System.IComparable",
        "System.IEquatable`1", "System.Func`1", "System.Func`2", "System.Func`3", "System.Func`4", "System.Action",
        "System.Action`1", "System.Lazy`1", "System.Linq.Enumerable", "System.Linq.IGrouping`2", "System.Linq.IOrderedEnumerable`1",
        "System.Text.Encoding", "System.Text.StringBuilder", "System.Text.UTF8Encoding", "System.Text.ASCIIEncoding",
        "System.Globalization.CultureInfo", "System.Globalization.NumberStyles", "System.Globalization.DateTimeStyles",
        "System.Net.WebUtility", "System.Web.HttpUtility", "System.Net.IPAddress",
        "System.Security.Cryptography.HMAC", "System.Security.Cryptography.HMACMD5", "System.Security.Cryptography.HMACSHA1",
        "System.Security.Cryptography.HMACSHA256", "System.Security.Cryptography.HMACSHA384", "System.Security.Cryptography.HMACSHA512",
        "System.Security.Cryptography.HashAlgorithm", "System.Security.Cryptography.KeyedHashAlgorithm",
        "System.Security.Cryptography.MD5", "System.Security.Cryptography.SHA1", "System.Security.Cryptography.SHA256",
        "System.Security.Cryptography.SHA384", "System.Security.Cryptography.SHA512",
        "System.Security.Cryptography.Aes", "System.Security.Cryptography.SymmetricAlgorithm",
        "System.Security.Cryptography.CipherMode", "System.Security.Cryptography.PaddingMode",
        "System.Security.Cryptography.ICryptoTransform", "System.Security.Cryptography.RandomNumberGenerator",
        "System.Security.Cryptography.RSA", "System.Security.Cryptography.RSAParameters",
        "System.Security.Cryptography.RSAEncryptionPadding", "System.Security.Cryptography.RSASignaturePadding",
        "System.Security.Cryptography.HashAlgorithmName", "System.Security.Cryptography.AsymmetricAlgorithm",
        "System.Security.Cryptography.X509Certificates.X509Certificate2", "System.Security.Cryptography.X509Certificates.X509Certificate",
        "System.Security.Cryptography.X509Certificates.RSACertificateExtensions",
        "System.Collections.IEnumerable", "System.Collections.IEnumerator", "System.IDisposable"
    };

    private static readonly Lazy<List<MetadataReference>> References = new(BuildReferences);

    public static string WrapperPreamble =>
        string.Join("\n", Usings.Select(u => $"using {u};")) + "\n";

    public CompiledExpression Compile(string body, bool isStatementBlock)
    {
        var key = (isStatementBlock ? "{" : "(") + body;
        return _cache.GetOrAdd(key, _ => CompileCore(body, isStatementBlock));
    }

    /// <summary>Parses "@(...)" / "@{...}" text. Returns false when the value is a literal.</summary>
    public static bool TryExtract(string value, out string body, out bool isStatementBlock)
    {
        body = string.Empty;
        isStatementBlock = false;
        var trimmed = value.Trim();
        if (trimmed.Length < 2 || trimmed[0] != '@') return false;

        if (trimmed[1] == '{')
        {
            isStatementBlock = true;
            body = trimmed.EndsWith('}') ? trimmed[2..^1] : trimmed[2..];
            return true;
        }
        if (trimmed[1] == '(')
        {
            body = trimmed.EndsWith(')') ? trimmed[2..^1] : trimmed[2..];
            return true;
        }
        return false;
    }

    /// <summary>True when the text starts like an expression but isn't closed — a real APIM save error.</summary>
    public static bool IsUnterminated(string value)
    {
        var t = value.Trim();
        return t.StartsWith("@(") && !t.EndsWith(')') || t.StartsWith("@{") && !t.EndsWith('}');
    }

    private CompiledExpression CompileCore(string body, bool isStatementBlock)
    {
        var prefix = WrapperPreamble +
                     "public static class __ApimExpression\n{\n" +
                     "    public static object __Evaluate(IContext context)\n    {\n" +
                     (isStatementBlock ? "" : "        return (object)(\n");
        var suffix = isStatementBlock ? "\n    }\n}\n" : "\n        );\n    }\n}\n";
        var bodyStartLine = prefix.Count(c => c == '\n');
        var source = prefix + body + suffix;

        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest));
        var compilation = CSharpCompilation.Create(
            "ApimExpression_" + Guid.NewGuid().ToString("N"),
            new[] { tree },
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Disable)
                .WithSpecificDiagnosticOptions(new Dictionary<string, ReportDiagnostic>
                {
                    // Reference-unification noise (Newtonsoft built against older BCL facades)
                    ["CS1701"] = ReportDiagnostic.Suppress,
                    ["CS1702"] = ReportDiagnostic.Suppress,
                    ["CS1705"] = ReportDiagnostic.Suppress
                }));

        var result = new CompiledExpression { Source = body, IsStatementBlock = isStatementBlock };

        foreach (var d in compilation.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning))
        {
            // Nullable/obsolete noise from our own wrapper isn't useful to a policy author
            if (d.Severity == DiagnosticSeverity.Warning && d.Id is "CS8632" or "CS0618" or "CS1998") continue;
            var pos = d.Location.GetLineSpan().StartLinePosition;
            result.Diagnostics.Add(new ExpressionDiagnostic(
                d.Severity == DiagnosticSeverity.Error ? "error" : "warning",
                Math.Max(1, pos.Line - bodyStartLine + 1), pos.Character + 1, d.GetMessage()));
        }

        if (result.Diagnostics.Any(d => d.Severity == "error"))
        {
            return result;
        }

        result.Diagnostics.AddRange(CheckAllowList(compilation, tree, bodyStartLine));
        if (result.Diagnostics.Any(d => d.Severity == "error"))
        {
            return result;
        }

        using var ms = new MemoryStream();
        var emit = compilation.Emit(ms);
        if (!emit.Success)
        {
            result.Diagnostics.Add(new ExpressionDiagnostic("error", 1, 1, "Expression failed to emit."));
            return result;
        }

        ms.Position = 0;
        var alc = new AssemblyLoadContext(null, isCollectible: true);
        var assembly = alc.LoadFromStream(ms);
        var method = assembly.GetType("__ApimExpression")!.GetMethod("__Evaluate", BindingFlags.Public | BindingFlags.Static)!;
        var del = (Func<IContext, object?>)Delegate.CreateDelegate(typeof(Func<IContext, object?>), method);

        return new CompiledExpression
        {
            Source = body,
            IsStatementBlock = isStatementBlock,
            Evaluate = del,
            Diagnostics = result.Diagnostics
        };
    }

    private static IEnumerable<ExpressionDiagnostic> CheckAllowList(CSharpCompilation compilation, SyntaxTree tree, int bodyStartLine)
    {
        var model = compilation.GetSemanticModel(tree);
        var root = tree.GetRoot();
        var classDecl = root.DescendantNodes().OfType<MethodDeclarationSyntax>().First();
        var seen = new HashSet<string>();

        foreach (var node in classDecl.Body!.DescendantNodes())
        {
            ITypeSymbol? type = null;
            switch (node)
            {
                case IdentifierNameSyntax or GenericNameSyntax or PredefinedTypeSyntax or QualifiedNameSyntax:
                    var symbol = model.GetSymbolInfo(node).Symbol;
                    type = symbol switch
                    {
                        ITypeSymbol t => t,
                        IMethodSymbol m => m.IsExtensionMethod ? m.ReducedFrom?.ContainingType ?? m.ContainingType : m.ContainingType,
                        IPropertySymbol p => p.ContainingType,
                        IFieldSymbol f => f.ContainingType,
                        _ => null
                    };
                    break;
                case ObjectCreationExpressionSyntax creation:
                    type = model.GetTypeInfo(creation).Type;
                    break;
            }

            if (type == null || type is ITypeParameterSymbol || type.TypeKind == TypeKind.Error) continue;
            var name = FullName(type);
            if (IsAllowed(type, name) || !seen.Add(name)) continue;

            var pos = node.GetLocation().GetLineSpan().StartLinePosition;
            yield return new ExpressionDiagnostic("error", Math.Max(1, pos.Line - bodyStartLine + 1), pos.Character + 1,
                $"'{name}' is not allowed in APIM policy expressions — APIM will reject this policy on publish.");
        }
    }

    private static bool IsAllowed(ITypeSymbol type, string fullName)
    {
        if (type is IArrayTypeSymbol array) return IsAllowed(array.ElementType, FullName(array.ElementType));
        if (type is INamedTypeSymbol { IsAnonymousType: true }) return true;
        if (type.SpecialType != SpecialType.None) return true;
        if (AllowedTypes.Contains(fullName)) return true;
        var ns = type.ContainingNamespace?.ToDisplayString() ?? string.Empty;
        if (AllowedNamespacePrefixes.Any(p => ns == p || ns.StartsWith(p + ".", StringComparison.Ordinal))) return true;
        // Generic args of allowed generics (e.g. Dictionary<string, JObject>) are checked on their own nodes
        return type is INamedTypeSymbol { IsGenericType: true } g && AllowedTypes.Contains(FullName(g.ConstructedFrom));
    }

    private static string FullName(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { IsGenericType: true } g)
        {
            var def = g.ConstructedFrom;
            var ns = def.ContainingNamespace?.ToDisplayString();
            return (string.IsNullOrEmpty(ns) ? "" : ns + ".") + def.MetadataName;
        }
        var n = type.ContainingNamespace?.ToDisplayString();
        return (string.IsNullOrEmpty(n) || type.ContainingNamespace!.IsGlobalNamespace ? "" : n + ".") + type.MetadataName;
    }

    private static List<MetadataReference> BuildReferences()
    {
        var refs = new List<MetadataReference>();
        var tpa = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "System.Private.CoreLib.dll", "System.Runtime.dll", "netstandard.dll", "System.Linq.dll",
            "System.Collections.dll", "System.Text.RegularExpressions.dll", "System.Text.Encoding.Extensions.dll",
            "System.Private.Uri.dll", "System.Runtime.Extensions.dll", "System.Runtime.Numerics.dll",
            "System.Net.Primitives.dll", "System.Security.Cryptography.dll", "System.Security.Cryptography.Algorithms.dll",
            "System.Security.Cryptography.Primitives.dll", "System.Security.Cryptography.X509Certificates.dll",
            "System.Xml.dll", "System.Xml.Linq.dll", "System.Private.Xml.dll", "System.Private.Xml.Linq.dll",
            "System.Xml.ReaderWriter.dll", "System.Xml.XDocument.dll", "System.Xml.XmlDocument.dll", "System.Xml.XPath.dll",
            "System.Web.HttpUtility.dll", "System.Collections.Concurrent.dll", "System.ObjectModel.dll", "System.Memory.dll",
            "System.Linq.Expressions.dll", "System.Dynamic.Runtime.dll", "System.ComponentModel.dll", "System.ComponentModel.Primitives.dll",
            "System.ComponentModel.TypeConverter.dll", "System.Runtime.Serialization.Primitives.dll", "System.Runtime.Serialization.Formatters.dll",
            "System.Collections.NonGeneric.dll", "System.Collections.Specialized.dll", "System.Text.Encodings.Web.dll", "System.Net.Http.dll"
        };
        refs.AddRange(tpa.Where(p => wanted.Contains(Path.GetFileName(p))).Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)));
        refs.Add(MetadataReference.CreateFromFile(typeof(Newtonsoft.Json.JsonConvert).Assembly.Location));
        refs.Add(MetadataReference.CreateFromFile(typeof(IContext).Assembly.Location));
        return refs;
    }
}
