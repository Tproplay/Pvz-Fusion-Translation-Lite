using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using PvzFusionLocalizer.Models;

namespace PvzFusionLocalizer.Services;

/// <summary>
/// Zero-dependency Model Context Protocol (MCP) JSON-RPC 2.0 stdio server so AI agents
/// can inspect localization tables, read untranslated strings/glossary, and write validated translations.
/// </summary>
public static class McpServer
{
    private static readonly JsonSerializerOptions JsonOutOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static async Task<int> RunAsync(string? repoPath)
    {
        var resolvedRoot = !string.IsNullOrWhiteSpace(repoPath)
            ? LocaleRepository.FindRepoRoot(repoPath) ?? Path.GetFullPath(repoPath)
            : LocaleRepository.FindRepoRoot(AppContext.BaseDirectory)
              ?? LocaleRepository.FindRepoRoot(Environment.CurrentDirectory)
              ?? Environment.CurrentDirectory;

        var repo = new LocaleRepository(resolvedRoot);

        using var stdin = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        using var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };

        while (true)
        {
            var line = await stdin.ReadLineAsync();
            if (line == null) break;
            if (string.IsNullOrWhiteSpace(line)) continue;

            JsonObject? req;
            try
            {
                req = JsonNode.Parse(line)?.AsObject();
            }
            catch
            {
                continue;
            }

            if (req == null) continue;
            var idNode = req["id"]?.DeepClone();
            var method = req["method"]?.GetValue<string>() ?? string.Empty;
            var paramsObj = req["params"] as JsonObject;

            if (method.StartsWith("notifications/", StringComparison.Ordinal))
            {
                continue;
            }

            JsonObject response;
            try
            {
                var result = Dispatch(repo, method, paramsObj);
                response = new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = idNode,
                    ["result"] = result
                };
            }
            catch (Exception ex)
            {
                response = new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = idNode,
                    ["error"] = new JsonObject
                    {
                        ["code"] = -32602,
                        ["message"] = ex.Message
                    }
                };
            }

            if (idNode != null)
            {
                await stdout.WriteLineAsync(response.ToJsonString(JsonOutOptions));
            }
        }

        return 0;
    }

    private static JsonNode Dispatch(LocaleRepository repo, string method, JsonObject? @params)
    {
        return method switch
        {
            "initialize" => new JsonObject
            {
                ["protocolVersion"] = "2024-11-05",
                ["capabilities"] = new JsonObject
                {
                    ["tools"] = new JsonObject()
                },
                ["serverInfo"] = new JsonObject
                {
                    ["name"] = "pvz-fusion-localizer",
                    ["version"] = "2.0.0"
                }
            },
            "ping" => new JsonObject(),
            "tools/list" => BuildToolsList(),
            "tools/call" => CallTool(repo, @params),
            _ => throw new InvalidOperationException($"Unsupported MCP method: {method}")
        };
    }

    private static JsonObject BuildToolsList()
    {
        var tools = new JsonArray
        {
            MakeTool(
                "list_locales",
                "List all available localization packs under localization/.",
                new JsonObject(),
                Array.Empty<string>()),
            MakeTool(
                "list_tables",
                "List all translation tables for a locale with entry, untranslated, and warning counts.",
                new JsonObject
                {
                    ["locale"] = Prop("string", "Locale folder code (e.g. 'en', 'es').")
                },
                new[] { "locale" }),
            MakeTool(
                "get_entries",
                "Fetch translation entries from a table with optional filtering and pagination.",
                new JsonObject
                {
                    ["locale"] = Prop("string", "Locale code (e.g. 'es')."),
                    ["table_id"] = Prop("string", "Table ID from list_tables (e.g. 'strings_main', 'almanac_plants')."),
                    ["only_untranslated"] = Prop("boolean", "Only return blank or untranslated rows."),
                    ["only_warnings"] = Prop("boolean", "Only return rows with linter warnings."),
                    ["search"] = Prop("string", "Case-insensitive substring search in key, Chinese, English, or target."),
                    ["offset"] = Prop("integer", "Pagination start index (default 0)."),
                    ["limit"] = Prop("integer", "Max rows to return (default 50, max 200).")
                },
                new[] { "locale", "table_id" }),
            MakeTool(
                "get_glossary",
                "Fetch canonical plant and zombie terminology for consistent translation.",
                new JsonObject
                {
                    ["locale"] = Prop("string", "Locale code (default 'en')."),
                    ["query"] = Prop("string", "Optional search text."),
                    ["limit"] = Prop("integer", "Max items (default 50, max 200).")
                },
                Array.Empty<string>()),
            MakeTool(
                "update_translations",
                "Apply batch translations to a table, validate tags/placeholders, skip protected enums, and save atomically.",
                new JsonObject
                {
                    ["locale"] = Prop("string", "Target locale code (e.g. 'es')."),
                    ["table_id"] = Prop("string", "Target table ID."),
                    ["translations"] = new JsonObject
                    {
                        ["type"] = "array",
                        ["description"] = "List of {key, target_text} updates.",
                        ["items"] = new JsonObject
                        {
                            ["type"] = "object",
                            ["properties"] = new JsonObject
                            {
                                ["key"] = Prop("string", "Exact entry key."),
                                ["target_text"] = Prop("string", "Translated string.")
                            },
                            ["required"] = new JsonArray("key", "target_text")
                        }
                    }
                },
                new[] { "locale", "table_id", "translations" }),
            MakeTool(
                "create_locale",
                "Create a new locale pack under localization/<code >.",
                new JsonObject
                {
                    ["code"] = Prop("string", "Locale code (e.g. 'es', 'pt-BR')."),
                    ["name"] = Prop("string", "English language name (e.g. 'Spanish')."),
                    ["native_name"] = Prop("string", "Native language name (optional)."),
                    ["seed_from_english"] = Prop("boolean", "If true, copy English text as initial values; false leaves targets blank.")
                },
                new[] { "code", "name" })
        };

        return new JsonObject { ["tools"] = tools };
    }

    private static JsonObject CallTool(LocaleRepository repo, JsonObject? @params)
    {
        var name = @params?["name"]?.GetValue<string>() ?? string.Empty;
        var args = @params?["arguments"] as JsonObject ?? new JsonObject();

        try
        {
            JsonNode payload = name switch
            {
                "list_locales" => ToolListLocales(repo),
                "list_tables" => ToolListTables(repo, args),
                "get_entries" => ToolGetEntries(repo, args),
                "get_glossary" => ToolGetGlossary(repo, args),
                "update_translations" => ToolUpdateTranslations(repo, args),
                "create_locale" => ToolCreateLocale(repo, args),
                _ => throw new InvalidOperationException($"Unknown tool: {name}")
            };

            return new JsonObject
            {
                ["content"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["type"] = "text",
                        ["text"] = payload.ToJsonString(JsonOutOptions)
                    }
                },
                ["isError"] = false
            };
        }
        catch (Exception ex)
        {
            return new JsonObject
            {
                ["content"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["type"] = "text",
                        ["text"] = ex.Message
                    }
                },
                ["isError"] = true
            };
        }
    }

    private static JsonObject ToolListLocales(LocaleRepository repo)
    {
        var arr = new JsonArray();
        foreach (var loc in repo.DiscoverLocales())
        {
            arr.Add(new JsonObject
            {
                ["code"] = loc.Code,
                ["name"] = loc.Name,
                ["native_name"] = loc.NativeName,
                ["font"] = loc.Font,
                ["game_version"] = loc.GameVersion
            });
        }
        return new JsonObject { ["repo_root"] = repo.RepoRoot, ["locales"] = arr };
    }

    private static JsonObject ToolListTables(LocaleRepository repo, JsonObject args)
    {
        var locale = args["locale"]?.GetValue<string>() ?? "en";
        var protectedKeys = repo.LoadProtectedKeys(locale);
        var arr = new JsonArray();
        foreach (var table in repo.GetTablesForLocale(locale))
        {
            var rows = repo.LoadTable(locale, table, protectedKeys);
            arr.Add(new JsonObject
            {
                ["id"] = table.Id,
                ["short_name"] = table.ShortName,
                ["category"] = table.Category,
                ["relative_path"] = table.RelativePath,
                ["total"] = rows.Count,
                ["untranslated"] = rows.Count(r => r.IsUntranslated),
                ["warnings"] = rows.Count(r => r.HasWarning)
            });
        }
        return new JsonObject { ["locale"] = locale, ["tables"] = arr };
    }

    private static JsonObject ToolGetEntries(LocaleRepository repo, JsonObject args)
    {
        var locale = args["locale"]?.GetValue<string>() ?? "en";
        var tableId = args["table_id"]?.GetValue<string>() ?? string.Empty;
        bool onlyUntran = args["only_untranslated"]?.GetValue<bool>() ?? false;
        bool onlyWarn = args["only_warnings"]?.GetValue<bool>() ?? false;
        var search = args["search"]?.GetValue<string>() ?? string.Empty;
        int offset = Math.Max(0, args["offset"]?.GetValue<int>() ?? 0);
        int limit = Math.Clamp(args["limit"]?.GetValue<int>() ?? 50, 1, 200);

        var table = repo.GetTablesForLocale(locale).FirstOrDefault(t => t.Id == tableId)
                    ?? throw new InvalidOperationException($"Unknown table_id '{tableId}'.");
        var rows = repo.LoadTable(locale, table);

        var filtered = rows.Where(e =>
        {
            if (onlyUntran && !e.IsUntranslated) return false;
            if (onlyWarn && !e.HasWarning) return false;
            if (!string.IsNullOrWhiteSpace(search))
            {
                return e.Key.Contains(search, StringComparison.OrdinalIgnoreCase)
                       || e.SourceChinese.Contains(search, StringComparison.OrdinalIgnoreCase)
                       || e.EnglishReference.Contains(search, StringComparison.OrdinalIgnoreCase)
                       || e.TargetText.Contains(search, StringComparison.OrdinalIgnoreCase);
            }
            return true;
        }).ToList();

        var slice = filtered.Skip(offset).Take(limit);
        var arr = new JsonArray();
        foreach (var e in slice)
        {
            arr.Add(new JsonObject
            {
                ["key"] = e.Key,
                ["source_chinese"] = e.SourceChinese,
                ["english_reference"] = e.EnglishReference,
                ["target_text"] = e.TargetText,
                ["is_protected"] = e.IsProtected,
                ["warning"] = e.Warning
            });
        }

        return new JsonObject
        {
            ["locale"] = locale,
            ["table_id"] = tableId,
            ["total_matched"] = filtered.Count,
            ["offset"] = offset,
            ["entries"] = arr
        };
    }

    private static JsonObject ToolGetGlossary(LocaleRepository repo, JsonObject args)
    {
        var locale = args["locale"]?.GetValue<string>() ?? "en";
        var query = args["query"]?.GetValue<string>() ?? string.Empty;
        int limit = Math.Clamp(args["limit"]?.GetValue<int>() ?? 50, 1, 200);

        var tables = repo.GetTablesForLocale(locale);
        var arr = new JsonArray();

        foreach (var id in new[] { "almanac_plants", "almanac_zombies" })
        {
            var table = tables.FirstOrDefault(t => t.Id == id);
            if (table == null) continue;
            var rows = repo.LoadTable(locale, table);
            foreach (var e in rows)
            {
                if (!e.Key.EndsWith(".type", StringComparison.Ordinal)) continue;
                if (!string.IsNullOrWhiteSpace(query)
                    && !e.SourceChinese.Contains(query, StringComparison.OrdinalIgnoreCase)
                    && !e.EnglishReference.Contains(query, StringComparison.OrdinalIgnoreCase)
                    && !e.TargetText.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                arr.Add(new JsonObject
                {
                    ["category"] = id == "almanac_plants" ? "Plant" : "Zombie",
                    ["source_chinese"] = e.SourceChinese,
                    ["english_reference"] = e.EnglishReference,
                    ["target_text"] = e.TargetText
                });
                if (arr.Count >= limit) break;
            }
            if (arr.Count >= limit) break;
        }

        return new JsonObject { ["locale"] = locale, ["glossary"] = arr };
    }

    private static JsonObject ToolUpdateTranslations(LocaleRepository repo, JsonObject args)
    {
        var locale = args["locale"]?.GetValue<string>() ?? throw new ArgumentException("locale is required.");
        var tableId = args["table_id"]?.GetValue<string>() ?? throw new ArgumentException("table_id is required.");
        var updates = args["translations"] as JsonArray ?? throw new ArgumentException("translations array is required.");

        var table = repo.GetTablesForLocale(locale).FirstOrDefault(t => t.Id == tableId)
                    ?? throw new InvalidOperationException($"Unknown table_id '{tableId}'.");
        var rows = repo.LoadTable(locale, table);
        var map = rows.ToDictionary(r => r.Key, StringComparer.Ordinal);

        int updated = 0;
        var skippedProtected = new JsonArray();
        var notFound = new JsonArray();
        var warnings = new JsonArray();

        foreach (var item in updates.OfType<JsonObject>())
        {
            var key = item["key"]?.GetValue<string>();
            var targetText = item["target_text"]?.GetValue<string>();
            if (key == null || targetText == null) continue;

            if (!map.TryGetValue(key, out var entry))
            {
                notFound.Add(key);
                continue;
            }
            if (entry.IsProtected)
            {
                skippedProtected.Add(key);
                continue;
            }

            entry.TargetText = targetText;
            var lintKind = entry.Key.EndsWith(".type", StringComparison.Ordinal) ? TableKind.FlatDict : table.Kind;
            entry.Warning = TranslationLinter.Validate(entry, lintKind, locale);
            if (entry.HasWarning)
            {
                warnings.Add(new JsonObject { ["key"] = key, ["warning"] = entry.Warning });
            }
            updated++;
        }

        if (updated > 0)
        {
            repo.SaveTable(locale, table, rows);
        }

        return new JsonObject
        {
            ["locale"] = locale,
            ["table_id"] = tableId,
            ["updated"] = updated,
            ["skipped_protected"] = skippedProtected,
            ["not_found"] = notFound,
            ["warnings"] = warnings
        };
    }

    private static JsonObject ToolCreateLocale(LocaleRepository repo, JsonObject args)
    {
        var code = args["code"]?.GetValue<string>() ?? throw new ArgumentException("code is required.");
        var name = args["name"]?.GetValue<string>() ?? code;
        var nativeName = args["native_name"]?.GetValue<string>() ?? name;
        bool seedFromEnglish = args["seed_from_english"]?.GetValue<bool>() ?? false;

        var manifest = repo.CreateLocale(code, name, nativeName, seedFromEnglish);
        return new JsonObject
        {
            ["code"] = manifest.Code,
            ["name"] = manifest.Name,
            ["native_name"] = manifest.NativeName,
            ["path"] = Path.Combine(repo.LocalizationRoot, manifest.Code)
        };
    }

    private static JsonObject MakeTool(string name, string description, JsonObject properties, string[] required)
    {
        var req = new JsonArray();
        foreach (var r in required) req.Add(r);

        return new JsonObject
        {
            ["name"] = name,
            ["description"] = description,
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = properties,
                ["required"] = req
            }
        };
    }

    private static JsonObject Prop(string type, string description) => new()
    {
        ["type"] = type,
        ["description"] = description
    };
}
