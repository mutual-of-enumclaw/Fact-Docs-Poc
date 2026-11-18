using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FaCT.DocDesigner.POC.Export;
using FaCT.DocDesigner.POC.Tests.Clauses;

namespace FaCT.DocDesigner.POC.Tests.Export;

/// <summary>Export DocGen Bundle: a saved version as a DocGen custom document template bundle.</summary>
public sealed class DocGenBundleExportTests(ClauseAppFactory factory) : IClassFixture<ClauseAppFactory>
{
	private readonly HttpClient _client = factory.CreateClient();

	private static string Unique(string name) => name + "-" + Guid.NewGuid().ToString("N")[..8];

	private async Task SaveAsync(string name, string html, string css = "", object? model = null, string kind = "templates", string? lang = null)
	{
		var response = await _client.PutAsJsonAsync($"/api/{kind}/{name}/draft" + (lang is null ? "" : "?lang=" + lang),
			new { project = new { }, html, css, model });
		Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
	}

	private async Task PublishAsync(string name, int version, string kind = "templates") =>
		Assert.True((await _client.PostAsync($"/api/{kind}/{name}/versions/{version}/publish", null)).IsSuccessStatusCode);

	private sealed record Bundle(string FileName, Dictionary<string, string> Files, string[] Warnings);

	private async Task<Bundle> ExportAsync(string name, string query = "")
	{
		using var response = await _client.GetAsync($"/api/templates/{name}/export.docgen.zip{query}");
		Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
		Assert.Equal("application/zip", response.Content.Headers.ContentType?.MediaType);
		var warnings = JsonSerializer.Deserialize<string[]>(Encoding.UTF8.GetString(
			Convert.FromBase64String(response.Headers.GetValues("X-Export-Warnings").Single())))!;
		using var archive = new ZipArchive(await response.Content.ReadAsStreamAsync());
		var files = archive.Entries.ToDictionary(e => e.FullName, e =>
		{
			using var reader = new StreamReader(e.Open());
			return reader.ReadToEnd();
		});
		return new Bundle(response.Content.Headers.ContentDisposition!.FileNameStar ?? response.Content.Headers.ContentDisposition.FileName!, files, warnings);
	}

	[Fact]
	public async Task A_saved_version_is_a_bundle_DocGen_can_read()
	{
		var name = Unique("dec");
		var html = "<div class=\"gd-doc\"><p>Policy No. {{ Policy.PolicyNumber }}</p>{% for Vehicle in Vehicles %}<p>{{ Vehicle.Year }}</p>{% endfor %}</div>";
		await SaveAsync(name, html, ".gd-doc{font-family:Arial}", JsonDocument.Parse("""{ "Policy": { "PolicyNumber": "CPP 1039223 01" } }""").RootElement);

		var bundle = await ExportAsync(name);

		Assert.Equal($"{name}-1.0.0.docgen.zip", bundle.FileName);
		Assert.Equal(
			new[] { $"{name}/1.0.0/manifest.json", $"{name}/1.0.0/model.json", $"{name}/1.0.0/print.css", $"{name}/1.0.0/template.liquid" },
			bundle.Files.Keys.Order(StringComparer.Ordinal));
		// the Liquid is kept for DocGen to fill
		Assert.Equal(html, bundle.Files[$"{name}/1.0.0/template.liquid"]);
		Assert.Contains(".gd-doc{font-family:Arial}", bundle.Files[$"{name}/1.0.0/print.css"]);
		Assert.Equal(DocGenBundleExporter.Manifest, bundle.Files[$"{name}/1.0.0/manifest.json"]);
		Assert.Equal("CPP 1039223 01", JsonDocument.Parse(bundle.Files[$"{name}/1.0.0/model.json"]).RootElement
			.GetProperty("Policy").GetProperty("PolicyNumber").GetString());
		Assert.Empty(bundle.Warnings);
	}

	[Fact]
	public async Task The_designer_version_is_the_bundles_version_and_the_published_one_is_the_default()
	{
		var name = Unique("dec");
		await SaveAsync(name, "<p>v1</p>");
		await PublishAsync(name, 1);
		await SaveAsync(name, "<p>v2</p>");

		Assert.Equal("<p>v1</p>", (await ExportAsync(name)).Files[$"{name}/1.0.0/template.liquid"]);
		Assert.Equal("<p>v2</p>", (await ExportAsync(name, "?version=2")).Files[$"{name}/2.0.0/template.liquid"]);
	}

	[Fact]
	public async Task Included_clauses_are_copied_in_with_their_CSS()
	{
		var clause = Unique("std");
		await SaveAsync(clause, "<p class=\"std\">Standard exclusions for {{ policy.number }}.</p>", ".std{color:#144835}", kind: "clauses");
		await PublishAsync(clause, 1, "clauses");
		var name = Unique("dec");
		await SaveAsync(name, $"<h1>Declarations</h1>{{% include '{clause}' %}}");

		var bundle = await ExportAsync(name);

		Assert.Equal("<h1>Declarations</h1><p class=\"std\">Standard exclusions for {{ policy.number }}.</p>", bundle.Files[$"{name}/1.0.0/template.liquid"]);
		Assert.Contains(".std{color:#144835}", bundle.Files[$"{name}/1.0.0/print.css"]);
	}

	[Fact]
	public async Task A_clause_without_a_published_version_stops_the_export()
	{
		var name = Unique("dec");
		await SaveAsync(name, "{% include 'no-such-clause' %}");

		using var response = await _client.GetAsync($"/api/templates/{name}/export.docgen.zip");

		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
		Assert.Contains("'no-such-clause' has no published version", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
	}

	[Fact]
	public async Task What_DocGen_prints_differently_is_listed()
	{
		var name = Unique("notice");
		await SaveAsync(name,
			"<div class=\"doc-setup ds-size-legal\"></div><p>Phone {{ agent.phone | mask: '(###) ###-####' }} | Fax</p>" +
			"<p>{{ insured.flag | checkmark }} {{ premium | currency }} {{ premium | mask: '#' }}</p>");

		var warnings = (await ExportAsync(name)).Warnings;

		Assert.Equal(
			[
				"DocGen doesn't have the 'checkmark' filter (check marks for Yes/No values): those values print as they are in the data.",
				"DocGen doesn't have the 'mask' filter (masks such as phone numbers): those values print as they are in the data.",
				"DocGen doesn't use Page Setup yet: the document prints on Letter with the standard margins and footer."
			],
			warnings);
	}

	[Fact]
	public async Task A_translation_is_its_own_DocGen_template()
	{
		var name = Unique("notice");
		await SaveAsync(name, "<p>Notice</p>");
		await SaveAsync(name, "<p>Aviso</p>", lang: "es");

		var bundle = await ExportAsync(name, "?lang=es");

		Assert.Equal($"{name}-es-1.0.0.docgen.zip", bundle.FileName);
		Assert.Contains("<p>Aviso</p>", bundle.Files[$"{name}-es/1.0.0/template.liquid"]);
		Assert.Equal(["This is the Spanish version: DocGen prints numbers, dates and its page footer in English (US)."], bundle.Warnings);
	}

	[Fact]
	public async Task An_unknown_template_is_not_found()
	{
		Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/templates/{Unique("none")}/export.docgen.zip")).StatusCode);
		Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync("/api/templates/bad%20name/export.docgen.zip")).StatusCode);
	}
}
