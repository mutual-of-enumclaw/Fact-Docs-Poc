using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FaCT.DocDesigner.POC.Rendering;
using FaCT.DocDesigner.POC.Templates;

namespace FaCT.DocDesigner.POC.Export;

/// <summary>What <see cref="DocGenBundleExporter"/> made: the zip and its file name, or why it couldn't.</summary>
public sealed record DocGenBundleExport(byte[]? Zip, string? FileName, IReadOnlyList<string> Warnings, string? Error);

/// <summary>
/// A saved template version as a DocGen custom document template bundle (fact-docgen docs/CUSTOM_DOCUMENTS.md, "Templates and
/// assets"): a zip holding <c>{template}/{version}.0.0/</c> with the three files DocGen reads, <c>template.liquid</c>,
/// <c>print.css</c> and <c>manifest.json</c>, plus <c>model.json</c>, the data the template was designed against (DocGen doesn't read
/// it: it is the shape of the data to send). Unzipped into DocGen's <c>custom-document-templates</c> container (or a local
/// <c>File</c> template folder) it is a published version. Designer version N is DocGen version N.0.0, so a bundle never replaces one
/// already published. What DocGen can't print the way the designer does is listed in <see cref="DocGenBundleExport.Warnings"/>.
/// </summary>
public sealed partial class DocGenBundleExporter(DocumentComposer composer)
{
	// Designer filters DocGen's composer doesn't have (it has currency, dollars, percent, number, decimal, shortdate, calc_round,
	// calc_value, sum, premium and lookup). Liquid skips a filter it doesn't know, so the value prints as it is in the data.
	private static readonly Dictionary<string, string> DesignerOnlyFilters = new(StringComparer.Ordinal)
	{
		["format"] = "number and date formats with a format language",
		["mask"] = "masks such as phone numbers",
		["checkmark"] = "check marks for Yes/No values",
		["barcode"] = "barcodes and QR codes",
		["chart"] = "charts"
	};

	/// <summary>The manifest of every bundle: the brand stylesheet and logos, which the designer prints every template with.</summary>
	public const string Manifest = "{\n  \"assets\": [\n    \"brand\"\n  ]\n}\n";

	/// <param name="name">The template's name in the designer; DocGen's has the same rules (letters, digits, "-", "_", at most 64).</param>
	/// <param name="language">The version's language: a translation is its own template in DocGen, "{name}-{code}".</param>
	public async Task<DocGenBundleExport> ExportAsync(string name, TemplateVersion template, DocumentLanguage language)
	{
		var bundleName = language == DocumentLanguages.English ? name : name + "-" + language.Code;
		if (!TemplateStore.IsValidName(bundleName))
		{
			return Failed($"'{bundleName}' can't be a DocGen template name: letters, numbers, \"-\" and \"_\", at most 64.");
		}

		var (liquid, css, error) = await composer.ComposeBundleAsync(template.Html, template.Css);
		if (error is not null)
		{
			return Failed(error);
		}

		var warnings = new List<string>();
		var filters = LiquidTag().Matches(liquid!)
			.SelectMany(tag => LiquidFilter().Matches(tag.Value).Select(m => m.Groups[1].Value))
			.Where(DesignerOnlyFilters.ContainsKey)
			.Distinct();
		foreach (var filter in filters.Order(StringComparer.Ordinal))
		{
			warnings.Add($"DocGen doesn't have the '{filter}' filter ({DesignerOnlyFilters[filter]}): those values print as they are in the data.");
		}
		if (liquid!.Contains("class=\"doc-setup", StringComparison.Ordinal))
		{
			warnings.Add("DocGen doesn't use Page Setup yet: the document prints on Letter with the standard margins and footer.");
		}
		if (language != DocumentLanguages.English)
		{
			warnings.Add($"This is the {language.Name} version: DocGen prints numbers, dates and its page footer in English (US).");
		}

		var folder = $"{bundleName}/{template.Version}.0.0/";
		using var zip = new MemoryStream();
		using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
		{
			Add(archive, folder + "template.liquid", liquid);
			Add(archive, folder + "print.css", css ?? string.Empty);
			Add(archive, folder + "manifest.json", Manifest);
			if (template.Model is { ValueKind: JsonValueKind.Object } model)
			{
				Add(archive, folder + "model.json", JsonSerializer.Serialize(model, Indented) + "\n");
			}
		}
		return new DocGenBundleExport(zip.ToArray(), $"{bundleName}-{template.Version}.0.0.docgen.zip", warnings, null);
	}

	private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

	private static DocGenBundleExport Failed(string error) => new(null, null, [], error);

	private static void Add(ZipArchive archive, string path, string text)
	{
		using var stream = archive.CreateEntry(path, CompressionLevel.Optimal).Open();
		var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);
		stream.Write(bytes);
	}

	// A Liquid output ({{ ... }}) or tag ({% ... %}), and a filter in one: "| name".
	[GeneratedRegex(@"\{\{.*?\}\}|\{%.*?%\}", RegexOptions.Singleline)]
	private static partial Regex LiquidTag();

	[GeneratedRegex(@"\|\s*([A-Za-z_][A-Za-z0-9_]*)")]
	private static partial Regex LiquidFilter();
}
