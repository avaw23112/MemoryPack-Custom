using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System;
using System.IO;
using System.Text;

namespace MemoryPack.Generator;

[Generator(LanguageNames.CSharp)]
public partial class MemoryPackGenerator : IIncrementalGenerator
{
    public const string MemoryPackableAttributeFullName = "MemoryPack.MemoryPackableAttribute";
    public const string MemoryPackUnionFormatterAttributeFullName = "MemoryPack.MemoryPackUnionFormatterAttribute";
    public const string GenerateTypeScriptAttributeFullName = "MemoryPack.GenerateTypeScriptAttribute";
    // 新增：输出目录配置属性名
    public const string OutputDirectoryPropertyName = "MemoryPackGenerator_OutputDirectory";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // 新增：设计时构建过滤（仅添加过滤，不改变原有流程）
        var isDesignTimeBuild = context.AnalyzerConfigOptionsProvider
            .Select((configOptions, token) =>
            {
                token.ThrowIfCancellationRequested();
                return configOptions.GlobalOptions.TryGetValue("build_property.DesignTimeBuild", out var value)
                    && value.Equals("true", StringComparison.OrdinalIgnoreCase);
            })
            .WithTrackingName("MemoryPack.MemoryPackable.0_IsDesignTimeBuild");

        RegisterMemoryPackable(context, isDesignTimeBuild);
        RegisterTypeScript(context);
    }

    void RegisterMemoryPackable(IncrementalGeneratorInitializationContext context, IncrementalValueProvider<bool> isDesignTimeBuild)
    {
        // 读取序列化信息日志目录（原有逻辑）
        var logProvider = context.AnalyzerConfigOptionsProvider
            .Select((configOptions, token) =>
            {
                if (configOptions.GlobalOptions.TryGetValue("build_property.MemoryPackGenerator_SerializationInfoOutputDirectory", out var path))
                {
                    return path;
                }
                return (string?)null;
            })
            .WithTrackingName("MemoryPack.MemoryPackable.0_AnalyzerConfigOptionsProvider");

        // 新增：读取代码输出目录配置
        var outputDirProvider = context.AnalyzerConfigOptionsProvider
            .Select((configOptions, token) =>
            {
                configOptions.GlobalOptions.TryGetValue($"build_property.{OutputDirectoryPropertyName}", out var path);
                return path; // 允许为null，使用默认行为
            })
            .WithTrackingName("MemoryPack.MemoryPackable.0_OutputDirectoryProvider");

        // 解析选项（原有逻辑）
        var parseOptions = context.ParseOptionsProvider
            .Select((parseOptions, token) =>
            {
                var csOptions = (CSharpParseOptions)parseOptions;
                var langVersion = csOptions.LanguageVersion;
                var net7 = csOptions.PreprocessorSymbolNames.Contains("NET7_0_OR_GREATER");
                return (langVersion, net7);
            })
            .WithTrackingName("MemoryPack.MemoryPackable.0_ParseOptionsProvider");

        // 处理[MemoryPackable]标记的类型（原有逻辑）
        var typeDeclarations = context.SyntaxProvider.ForAttributeWithMetadataName(
                MemoryPackableAttributeFullName,
                predicate: static (node, token) =>
                {
                    return (node is ClassDeclarationSyntax
                                 or StructDeclarationSyntax
                                 or RecordDeclarationSyntax
                                 or InterfaceDeclarationSyntax);
                },
                transform: static (context, token) =>
                {
                    return (TypeDeclarationSyntax)context.TargetNode;
                })
            .WithTrackingName("MemoryPack.MemoryPackable.1_ForAttributeMemoryPackableAttribute");

        // 处理[MemoryPackUnionFormatter]标记的类型（原有逻辑）
        var typeDeclarations2 = context.SyntaxProvider.ForAttributeWithMetadataName(
                MemoryPackUnionFormatterAttributeFullName,
                predicate: static (node, token) =>
                {
                    return (node is ClassDeclarationSyntax);
                },
                transform: static (context, token) =>
                {
                    return (TypeDeclarationSyntax)context.TargetNode;
                })
            .WithTrackingName("MemoryPack.MemoryPackable.1_ForAttributeMemoryPackUnion");

        // 第一个生成逻辑：新增设计时过滤（不改变原有组合逻辑）
        {
            var source = typeDeclarations
                .Combine(context.CompilationProvider)
                .WithComparer(Comparer.Instance)
                .Combine(logProvider)
                .Combine(parseOptions)
                .Combine(outputDirProvider)
                .Combine(isDesignTimeBuild) // 新增：组合过滤条件
                .Where(t => !t.Right) // 新增：设计时构建不生成
                .WithTrackingName("MemoryPack.MemoryPackable.2_MemoryPackableCombined");

            context.RegisterSourceOutput(source, static (context, source) =>
            {
                // 原有参数解析逻辑不变（仅调整解构层级）
                var (((((typeDeclaration, compilation), logPath), (langVersion, net7)), outputDir), _) = source;
                Generate(typeDeclaration, compilation, logPath,
                    new GeneratorContext(context, langVersion, net7, outputDir));
            });
        }

        // 第二个生成逻辑：同样新增设计时过滤
        {
            var source = typeDeclarations2
                .Combine(context.CompilationProvider)
                .WithComparer(Comparer.Instance)
                .Combine(logProvider)
                .Combine(parseOptions)
                .Combine(outputDirProvider)
                .Combine(isDesignTimeBuild) // 新增：组合过滤条件
                .Where(t => !t.Right) // 新增：设计时构建不生成
                .WithTrackingName("MemoryPack.MemoryPackable.2_MemoryPackUnionCombined");

            context.RegisterSourceOutput(source, static (context, source) =>
            {
                // 原有参数解析逻辑不变
                var (((((typeDeclaration, compilation), logPath), (langVersion, net7)), outputDir), _) = source;
                Generate(typeDeclaration, compilation, logPath,
                    new GeneratorContext(context, langVersion, net7, outputDir));
            });
        }
    }

    // 原有RegisterTypeScript方法保持不变
    void RegisterTypeScript(IncrementalGeneratorInitializationContext context)
    {
        // （原有代码未修改）
        var typeScriptEnabled = context.AnalyzerConfigOptionsProvider
            .Select((configOptions, token) =>
            {
                var isDesignTimeBuild = configOptions.GlobalOptions.TryGetValue("build_property.DesignTimeBuild", out var designTimeBuild) && designTimeBuild == "true";

                string? path;
                if (!configOptions.GlobalOptions.TryGetValue("build_property.MemoryPackGenerator_TypeScriptOutputDirectory", out path))
                {
                    path = null;
                }
                string ext;
                if (!configOptions.GlobalOptions.TryGetValue("build_property.MemoryPackGenerator_TypeScriptImportExtension", out ext!))
                {
                    ext = ".js";
                }

                string convertProp;
                if (!configOptions.GlobalOptions.TryGetValue("build_property.MemoryPackGenerator_TypeScriptConvertPropertyName", out convertProp!))
                {
                    convertProp = "true";
                }

                if (!configOptions.GlobalOptions.TryGetValue("build_property.MemoryPackGenerator_TypeScriptEnableNullableTypes", out var enableNullableTypes))
                {
                    enableNullableTypes = "false";
                }

                if (!bool.TryParse(convertProp, out var convert)) convert = true;

                if (path == null) return null;

                return new TypeScriptGenerateOptions
                {
                    OutputDirectory = path,
                    ImportExtension = ext,
                    ConvertPropertyName = convert,
                    EnableNullableTypes = bool.TryParse(enableNullableTypes, out var enabledNullableTypesParsed) && enabledNullableTypesParsed,
                    IsDesignTimeBuild = isDesignTimeBuild
                };
            });

        var typeScriptDeclarations = context.SyntaxProvider.ForAttributeWithMetadataName(
                GenerateTypeScriptAttributeFullName,
                predicate: static (node, token) =>
                {
                    return (node is ClassDeclarationSyntax
                                 or RecordDeclarationSyntax
                                 or InterfaceDeclarationSyntax);
                },
                transform: static (context, token) =>
                {
                    return (TypeDeclarationSyntax)context.TargetNode;
                });

        var typeScriptGenerateSource = typeScriptDeclarations
            .Combine(context.CompilationProvider)
            .WithComparer(Comparer.Instance)
            .Combine(typeScriptEnabled)
            .Where(x => x.Right != null)
            .Collect();

        context.RegisterSourceOutput(typeScriptGenerateSource, static (context, source) =>
        {
            ReferenceSymbols? reference = null;
            string? generatePath = null;

            var unionMap = new Dictionary<ITypeSymbol, ITypeSymbol>(SymbolEqualityComparer.Default);
            foreach (var item in source)
            {
                var tsOptions = item.Right;
                if (tsOptions == null) continue;
                if (tsOptions.IsDesignTimeBuild) continue;

                var syntax = item.Left.Item1;
                var compilation = item.Left.Item2;
                var semanticModel = compilation.GetSemanticModel(syntax.SyntaxTree);
                var typeSymbol = semanticModel.GetDeclaredSymbol(syntax, context.CancellationToken) as ITypeSymbol;
                if (typeSymbol == null) continue;
                if (reference == null)
                {
                    reference = new ReferenceSymbols(compilation);
                }

                if (generatePath is null && item.Right is { } options)
                {
                    generatePath = options.OutputDirectory;
                }

                var isUnion = typeSymbol.ContainsAttribute(reference.MemoryPackUnionAttribute);

                if (isUnion)
                {
                    var unionTags = typeSymbol.GetAttributes()
                        .Where(x => SymbolEqualityComparer.Default.Equals(x.AttributeClass, reference.MemoryPackUnionAttribute))
                        .Where(x => x.ConstructorArguments.Length == 2)
                        .Select(x => (INamedTypeSymbol)x.ConstructorArguments[1].Value!);
                    foreach (var implType in unionTags)
                    {
                        unionMap[implType] = typeSymbol;
                    }
                }
            }

            if (generatePath != null)
            {
                var collector = new TypeCollector();
                foreach (var item in source)
                {
                    var typeDeclaration = item.Left.Item1;
                    var compilation = item.Left.Item2;

                    if (reference == null)
                    {
                        reference = new ReferenceSymbols(compilation);
                    }

                    var meta = GenerateTypeScript(typeDeclaration, compilation, item.Right!, context, reference, unionMap);
                    if (meta != null)
                    {
                        collector.Visit(meta, false);
                    }
                }

                GenerateEnums(collector.GetEnums(), generatePath);

                var runtime = new[]{
                    ("MemoryPackWriter.ts", TypeScriptRuntime.MemoryPackWriter),
                    ("MemoryPackReader.ts", TypeScriptRuntime.MemoryPackReader),
                };

                foreach (var item in runtime)
                {
                    var filePath = Path.Combine(generatePath, item.Item1);
                    if (!File.Exists(filePath))
                    {
                        File.WriteAllText(filePath, item.Item2, new UTF8Encoding(false));
                    }
                }
            }
        });
    }

    class Comparer : IEqualityComparer<(TypeDeclarationSyntax, Compilation)>
    {
        public static readonly Comparer Instance = new Comparer();
        private static readonly SymbolEqualityComparer SymbolComparer = SymbolEqualityComparer.Default;

        public bool Equals((TypeDeclarationSyntax, Compilation) x, (TypeDeclarationSyntax, Compilation) y)
        {
            // 从语法树和编译上下文获取类型符号
            var xSymbol = GetTypeSymbol(x.Item1, x.Item2);
            var ySymbol = GetTypeSymbol(y.Item1, y.Item2);

            // 若任一符号为null，退化到语法比较（避免异常）
            if (xSymbol == null || ySymbol == null)
                return x.Item1.Equals(y.Item1);

            // 比较类型符号（包含元数据，如程序集）
            return SymbolComparer.Equals(xSymbol, ySymbol);
        }

        public int GetHashCode((TypeDeclarationSyntax, Compilation) obj)
        {
            var symbol = GetTypeSymbol(obj.Item1, obj.Item2);
            if (symbol != null)
                return SymbolComparer.GetHashCode(symbol); // 基于类型符号哈希
            return obj.Item1.GetHashCode(); // 退化到语法哈希
        }

        // 辅助方法：从语法节点和编译上下文获取类型符号
        private static ITypeSymbol? GetTypeSymbol(TypeDeclarationSyntax syntax, Compilation compilation)
        {
            var semanticModel = compilation.GetSemanticModel(syntax.SyntaxTree);
            return semanticModel.GetDeclaredSymbol(syntax) as ITypeSymbol;
        }
    }


    // 新增：修改GeneratorContext以支持输出目录
    class GeneratorContext : IGeneratorContext
    {
        SourceProductionContext context;

        // 新增：输出目录字段
        public string? OutputDirectory { get; }

        public GeneratorContext(SourceProductionContext context, LanguageVersion languageVersion, bool isNet70OrGreater, string? outputDirectory)
        {
            this.context = context;
            this.LanguageVersion = languageVersion;
            this.IsNet7OrGreater = isNet70OrGreater;
            this.OutputDirectory = outputDirectory; // 接收输出目录
        }

        public CancellationToken CancellationToken => context.CancellationToken;

        public LanguageVersion LanguageVersion { get; }

        public bool IsNet7OrGreater { get; }

        public bool IsForUnity => false;

        public void AddSource(string hintName, string source)
        {
            if (!string.IsNullOrEmpty(OutputDirectory))
            {
                try
                {
                    // 为Unity环境生成唯一的文件名，避免不同类型冲突
                    var uniqueHintName = $"{hintName}.g.cs"; // 添加生成文件标识
                    var fullPath = Path.GetFullPath(Path.Combine(OutputDirectory, uniqueHintName));
                    var directory = Path.GetDirectoryName(fullPath);
                    if (!Directory.Exists(directory))
                    {
                        Directory.CreateDirectory(directory);
                    }

                    // 改进内容比较逻辑，确保编码一致
                    bool needWrite = true;
                    if (File.Exists(fullPath))
                    {
                        // 读取现有文件时使用相同编码
                        var existingContent = File.ReadAllText(fullPath, new UTF8Encoding(false));
                        // 忽略换行符差异（Unity在不同平台可能有换行符转换）
                        var normalizedExisting = existingContent.Replace("\r\n", "\n").TrimEnd('\n');
                        var normalizedNew = source.Replace("\r\n", "\n").TrimEnd('\n');
                        needWrite = normalizedExisting != normalizedNew;
                    }

                    if (needWrite)
                    {
                        // 写入时使用原子操作，避免Unity编译中途读取不完整文件
                        var tempPath = $"{fullPath}.tmp";
                        File.WriteAllText(tempPath, source, new UTF8Encoding(false));
                        // 替换目标文件
                        if (File.Exists(fullPath))
                        {
                            File.Delete(fullPath);
                        }
                        File.Move(tempPath, fullPath);
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.WriteLine($"Failed to write to custom directory: {ex.Message}");
                    context.AddSource(hintName, source);
                }
            }
            else
            {
                context.AddSource(hintName, source);
            }
        }

        public void ReportDiagnostic(Diagnostic diagnostic)
        {
            context.ReportDiagnostic(diagnostic);
        }
    }
}
