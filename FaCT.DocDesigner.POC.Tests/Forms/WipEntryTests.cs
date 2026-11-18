using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FaCT.DocDesigner.POC.Legacy;
using FaCT.DocDesigner.POC.Rendering;
using FaCT.DocDesigner.POC.Tests.Clauses;
using FaCT.DocDesigner.POC.Tests.Import;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using PuppeteerSharp;
using UglyToad.PdfPig;

namespace FaCT.DocDesigner.POC.Tests.Forms;

/// <summary>WIP forms: fields the user types in are inputs while the form is filled in and print what was typed.</summary>
public sealed class WipEntryTests(ClauseAppFactory factory) : IClassFixture<ClauseAppFactory>
{
	private readonly HttpClient _client = factory.CreateClient();

	// What the designer exports for a manual field (designer.js entryExpression).
	private const string Form =
		"<section class=\"form-page\">" +
		"<span class=\"abs field\" data-legacy-field=\"DAY\" data-entry=\"manual\" style=\"left:100px;top:100px;width:40px;height:16px\">" +
		"{% if interactive %}<input class=\"wip-input\" name=\"DAY\" maxlength=\"2\" value=\"{{ entry.DAY }}\">{% else %}{{ entry.DAY }}{% endif %}</span>" +
		"<span class=\"abs field\" data-legacy-field=\"MONTH\" data-entry=\"manual\" style=\"left:200px;top:100px;width:120px;height:16px\">" +
		"{% if interactive %}<input class=\"wip-input\" name=\"MONTH\" maxlength=\"10\" value=\"{{ entry.MONTH }}\">{% else %}{{ entry.MONTH }}{% endif %}</span>" +
		"<span class=\"abs field\" data-legacy-field=\"POLICYNUM\" style=\"left:100px;top:200px;width:200px;height:16px\">{{ policy.number }}</span>" +
		"</section>";

	private DocumentComposer Composer => factory.Services.GetRequiredService<DocumentComposer>();

	private static JsonElement Policy => JsonDocument.Parse("{ \"policy\": { \"number\": \"MCS-1234\" } }").RootElement;

	[Fact]
	public async Task Filling_in_shows_an_input_per_field_with_what_was_typed()
	{
		var data = WipEntries.Data(Policy, interactive: true, new Dictionary<string, string> { ["DAY"] = "15" });
		var html = (await Composer.ComposeAsync(Form, "", data)).Html!;
		Assert.Matches("<input[^>]*name=\"DAY\"[^>]*>", html);
		Assert.Matches("<input[^>]*maxlength=\"2\"[^>]*>", html);
		Assert.Matches("<input[^>]*value=\"15\"[^>]*>", html);
		Assert.Matches("<input[^>]*name=\"MONTH\"[^>]*value=\"\"[^>]*>", html);
		Assert.Contains(">MCS-1234</span>", html);
	}

	[Fact]
	public async Task Printing_shows_the_typed_values_as_text()
	{
		var data = WipEntries.Data(Policy, interactive: false, new Dictionary<string, string> { ["DAY"] = "15", ["MONTH"] = "March" });
		var html = (await Composer.ComposeAsync(Form, "", data)).Html!;
		Assert.DoesNotContain("<input", html);
		Assert.Contains("\">15</span>", html);
		Assert.Contains("\">March</span>", html);
	}

	[Fact]
	public async Task A_typed_value_cannot_inject_markup()
	{
		var typed = new Dictionary<string, string> { ["DAY"] = "\"><script>alert(1)</script>", ["MONTH"] = "<b>x</b>" };
		foreach (var interactive in new[] { true, false })
		{
			var html = (await Composer.ComposeAsync(Form, "", WipEntries.Data(Policy, interactive, typed))).Html!;
			Assert.DoesNotContain("<script", html);
			Assert.DoesNotContain("<b>x</b>", html);
		}
	}

	[Fact]
	public void The_data_keeps_the_policy_and_replaces_example_entries()
	{
		var policy = JsonDocument.Parse("{ \"policy\": { \"number\": \"A\" }, \"entry\": { \"DAY\": \"1\" }, \"interactive\": false }").RootElement;
		var filling = WipEntries.Data(policy, interactive: true, entries: null);
		Assert.True(filling.GetProperty("interactive").GetBoolean());
		Assert.Equal("1", filling.GetProperty("entry").GetProperty("DAY").GetString());
		var printing = WipEntries.Data(policy, interactive: false, new Dictionary<string, string> { ["MONTH"] = "May" });
		Assert.Equal("A", printing.GetProperty("policy").GetProperty("number").GetString());
		Assert.False(printing.GetProperty("entry").TryGetProperty("DAY", out _));
		Assert.Equal("May", printing.GetProperty("entry").GetProperty("MONTH").GetString());
		Assert.Equal(JsonValueKind.Object, WipEntries.Data(Policy, true, null).GetProperty("entry").ValueKind);
	}

	[Fact]
	public void A_field_on_several_pages_takes_the_first_value_filled_in()
	{
		var (entries, error) = WipEntries.Read(new FormCollection(new Dictionary<string, StringValues>
		{
			["DAY"] = new(["", "15"]),
			["MONTH"] = new(["May", "June"])
		}));
		Assert.Null(error);
		Assert.Equal("15", entries!["DAY"]);
		Assert.Equal("May", entries["MONTH"]);
	}

	[Theory]
	[InlineData("1DAY")]
	[InlineData("DAY NAME")]
	[InlineData("entry.DAY")]
	[InlineData("")]
	public void Only_field_names_are_accepted(string key)
	{
		var (entries, error) = WipEntries.Read(new FormCollection(new Dictionary<string, StringValues> { [key] = "x" }));
		Assert.Null(entries);
		Assert.NotNull(error);
	}

	[Fact]
	public void Too_long_a_value_is_refused()
	{
		var (entries, error) = WipEntries.Read(new FormCollection(new Dictionary<string, StringValues> { ["DAY"] = new string('x', WipEntries.MaxValueLength + 1) }));
		Assert.Null(entries);
		Assert.Contains("longer than", error);
	}

	// ---- endpoints ---------------------------------------------------------------------------------------------------

	private async Task<string> SaveAsync()
	{
		var name = "wip-" + Guid.NewGuid().ToString("N")[..8];
		(await _client.PutAsJsonAsync($"/api/templates/{name}/draft",
			new { project = new { }, html = Form, css = "", model = new { policy = new { number = "MCS-1234" } } })).EnsureSuccessStatusCode();
		return name;
	}

	[Fact]
	public async Task The_fill_in_page_is_a_form_that_posts_to_the_print()
	{
		var name = await SaveAsync();
		using var response = await _client.GetAsync($"/api/templates/{name}/fill.html");
		var page = await response.Content.ReadAsStringAsync();
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		Assert.Contains("form-action 'self'", response.Headers.GetValues("Content-Security-Policy").Single());
		Assert.Contains($"<form class=\"wip-fill\" method=\"post\" accept-charset=\"utf-8\" target=\"_blank\" action=\"/api/templates/{name}/fill.pdf?version=1\">", page);
		Assert.Matches("<input[^>]*name=\"DAY\"", page);
		Assert.Contains("MCS-1234", page);
		Assert.True(page.IndexOf("<form", StringComparison.Ordinal) < page.IndexOf("<section class=\"form-page\"", StringComparison.Ordinal));
		var csp = response.Headers.GetValues("Content-Security-Policy").Single();
		var nonce = System.Text.RegularExpressions.Regex.Match(csp, "script-src 'nonce-([^']+)'").Groups[1].Value;
		Assert.NotEmpty(nonce);
		Assert.Contains($"</form><script nonce=\"{nonce}\">", page);
		Assert.EndsWith("</script></body></html>", page);
	}

	[Fact]
	public async Task The_print_has_what_was_typed_and_the_policy_data()
	{
		var name = await SaveAsync();
		using var response = await _client.PostAsync($"/api/templates/{name}/fill.pdf?version=1",
			new FormUrlEncodedContent(new Dictionary<string, string> { ["DAY"] = "15", ["MONTH"] = "March" }));
		Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
		using var pdf = PdfDocument.Open(await response.Content.ReadAsByteArrayAsync());
		var words = pdf.GetPage(1).GetWords().Select(w => w.Text).ToList();
		Assert.Contains("15", words);
		Assert.Contains("March", words);
		Assert.Contains("MCS-1234", words);
		Assert.Contains("DRAFT", string.Concat(pdf.GetPage(1).Letters.Select(l => l.Value)));
	}

	[Fact]
	public async Task The_gallery_marks_wip_forms()
	{
		var wip = await SaveAsync();
		var plain = "wip-plain-" + Guid.NewGuid().ToString("N")[..8];
		(await _client.PutAsJsonAsync($"/api/templates/{plain}/draft", new { project = new { }, html = "<p>{{ policy.number }}</p>", css = "" })).EnsureSuccessStatusCode();
		var gallery = await _client.GetFromJsonAsync<JsonElement[]>("/api/gallery?kind=templates");
		Assert.True(gallery!.Single(e => e.GetProperty("name").GetString() == wip).GetProperty("filledIn").GetBoolean());
		Assert.False(gallery!.Single(e => e.GetProperty("name").GetString() == plain).GetProperty("filledIn").GetBoolean());
	}

	[Fact]
	public async Task The_print_refuses_other_posts()
	{
		var name = await SaveAsync();
		Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync($"/api/templates/{name}/fill.pdf", new { DAY = "1" })).StatusCode);
		Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsync($"/api/templates/{name}/fill.pdf",
			new FormUrlEncodedContent(new Dictionary<string, string> { ["bad name"] = "1" }))).StatusCode);
		Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/api/templates/wip-missing-x/fill.html")).StatusCode);
	}

	// ---- a field in a text area: the words after it move along as it widens, wrap, and push the lines below down ----------

	private const string Font = "font-family:Arial, Helvetica, sans-serif;font-size:12px;line-height:14px";

	// A 300px text area at (100, 100). Line 1: "Limit of $" is 120px wide, the field reserves 12px (up to 180px, the rest of
	// the area), so "for" starts at 100 + 120 + 12 = 232px = 174pt. Line 2 starts 4px below line 1 (14px high).
	private static readonly string FlowArea =
		"<section class=\"form-page\"><div class=\"abs flow-area\" style=\"position:absolute;left:100px;top:100px;width:300px\">" +
		"<div class=\"flow\" style=\"margin-left:0px;margin-top:0px\">" +
		$"<span class=\"run\" style=\"width:120px;{Font}\">Limit of $</span>" +
		$"<span class=\"field\" data-legacy-field=\"LIMIT\" data-entry=\"manual\" style=\"min-width:12px;max-width:180px;{Font}\">" +
		"{% if interactive %}<input class=\"wip-input\" name=\"LIMIT\" maxlength=\"60\" value=\"{{ entry.LIMIT }}\">{% else %}{{ entry.LIMIT }}{% endif %}</span>" +
		$"<span class=\"run\" style=\"width:150px;{Font}\"> for each accident</span></div>" +
		$"<div class=\"flow\" style=\"margin-left:0px;margin-top:4px\"><span class=\"run\" style=\"width:200px;{Font}\">Second line here</span></div>" +
		"</div></section>";

	private async Task<List<UglyToad.PdfPig.Content.Word>> PrintedWordsAsync(string limit)
	{
		var data = new System.Text.Json.Nodes.JsonObject { ["interactive"] = false, ["entry"] = new System.Text.Json.Nodes.JsonObject { ["LIMIT"] = limit } };
		using var response = await _client.PostAsJsonAsync("/api/render", new { html = FlowArea, css = "", data });
		Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
		using var pdf = PdfDocument.Open(await response.Content.ReadAsByteArrayAsync());
		return pdf.GetPage(1).GetWords().ToList();
	}

	private static UglyToad.PdfPig.Content.Word Word(List<UglyToad.PdfPig.Content.Word> words, string text) =>
		words.FirstOrDefault(w => w.Text == text)
		?? throw new Xunit.Sdk.XunitException($"\"{text}\" not printed: " + string.Join(" | ", words.Select(w => $"{w.Text}@{w.BoundingBox.Left:0.0},{w.BoundingBox.Bottom:0.0}")));

	[Fact]
	public async Task A_blank_field_leaves_the_text_area_as_it_is()
	{
		var words = await PrintedWordsAsync("");
		Assert.Equal(75, Word(words, "Limit").BoundingBox.Left, 0.6);
		// the run after the field starts at 174pt; "for" follows its leading space
		Assert.Equal(174 + 2.5, Word(words, "for").BoundingBox.Left, 0.6);
		// line 2 is 14 + 4 = 18px = 13.5pt below line 1
		Assert.Equal(Word(words, "Limit").BoundingBox.Bottom - 13.5, Word(words, "Second").BoundingBox.Bottom, 0.3);
	}

	[Fact]
	public async Task A_longer_value_pushes_the_rest_of_the_line_along()
	{
		var blank = await PrintedWordsAsync("");
		var words = await PrintedWordsAsync("500");
		Assert.Equal(165, Word(words, "500").BoundingBox.Left, 0.6);
		// pushed right by the value's width beyond the 9pt reserved for it, on the same baseline
		Assert.Equal(Word(blank, "for").BoundingBox.Left + Word(words, "500").BoundingBox.Width - 9, Word(words, "for").BoundingBox.Left, 1.0);
		Assert.True(Word(words, "for").BoundingBox.Left > Word(words, "500").BoundingBox.Right, "the value overlaps the words after it");
		Assert.Equal(Word(words, "Limit").BoundingBox.Bottom, Word(words, "500").BoundingBox.Bottom, 0.5);
		Assert.Equal(Word(words, "Limit").BoundingBox.Bottom, Word(words, "for").BoundingBox.Bottom, 0.5);
		Assert.Equal(Word(blank, "Second").BoundingBox.Bottom, Word(words, "Second").BoundingBox.Bottom, 0.3);
	}

	[Fact]
	public async Task What_no_longer_fits_wraps_and_pushes_the_lines_below_down()
	{
		var blank = await PrintedWordsAsync("");
		var words = await PrintedWordsAsync("1,000,000");
		Assert.Equal(165, Word(words, "1,000,000").BoundingBox.Left, 0.6);
		// 120 + 57 + 150 > 300: " for each accident" starts the next line of the area, 14px = 10.5pt down
		Assert.Equal(75 + 2.5, Word(words, "for").BoundingBox.Left, 0.6);
		Assert.Equal(Word(words, "Limit").BoundingBox.Bottom - 10.5, Word(words, "for").BoundingBox.Bottom, 0.3);
		Assert.Equal(Word(blank, "Second").BoundingBox.Bottom - 10.5, Word(words, "Second").BoundingBox.Bottom, 0.3);
	}

	[Fact]
	public async Task A_value_wider_than_its_line_wraps_inside_the_field_and_nothing_is_cut_off()
	{
		const string name = "Acme Trucking and Logistics Services of Washington";
		var blank = await PrintedWordsAsync("");
		var words = await PrintedWordsAsync(name);
		Assert.All(name.Split(' '), w => Word(words, w));
		var first = Word(words, "Acme").BoundingBox;
		var last = Word(words, "Washington").BoundingBox;
		Assert.True(last.Bottom < first.Bottom - 5, "the value should wrap onto a second line");
		Assert.True(words.Where(w => name.Contains(w.Text)).All(w => w.BoundingBox.Right <= 100 * 0.75 + 300 * 0.75 + 0.5), "the value runs past the text area");
		// everything after it moves down by the extra lines
		Assert.True(Word(words, "Second").BoundingBox.Bottom <= Word(blank, "Second").BoundingBox.Bottom - 20, "the next line was not pushed down");
		Assert.True(Word(words, "for").BoundingBox.Top < last.Bottom, "the words after the field overlap it");
	}

	[Fact]
	public async Task Filling_in_a_text_area_field_shows_an_inline_input()
	{
		var data = WipEntries.Data(Policy, interactive: true, entries: null);
		var html = (await Composer.ComposeAsync(FlowArea, "", data)).Html!;
		Assert.Matches("<span class=\"field\"[^>]*><input[^>]*name=\"LIMIT\"[^>]*></span><span class=\"run\"", html);
		Assert.Contains(".form-page .flow > .field .wip-input { display: inline-block;", html);
	}

	[Fact]
	public async Task A_landscape_form_page_prints_landscape_next_to_portrait_ones()
	{
		const string html = "<section class=\"form-page\"><span class=\"abs\" style=\"position:absolute;left:96px;top:96px\">Portrait</span></section>" +
			"<section class=\"form-page form-page-landscape\"><span class=\"abs\" style=\"position:absolute;left:960px;top:96px\">Landscape</span></section>";
		using var response = await _client.PostAsJsonAsync("/api/render", new { html, css = "", data = new { } });
		Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
		using var pdf = PdfDocument.Open(await response.Content.ReadAsByteArrayAsync());
		Assert.Equal(2, pdf.NumberOfPages);
		Assert.Equal((612, 792), ((int)pdf.GetPage(1).Width, (int)pdf.GetPage(1).Height));
		Assert.Equal((792, 612), ((int)pdf.GetPage(2).Width, (int)pdf.GetPage(2).Height));
		// the right-hand side of the landscape sheet is printed, not cut off at portrait width
		Assert.Equal(720, pdf.GetPage(2).GetWords().Single(w => w.Text == "Landscape").BoundingBox.Left, 1.0);
	}

	[Fact]
	public void The_fill_in_page_keeps_a_field_on_several_pages_in_step_under_its_nonce()
	{
		var page = WipEntries.FillPage("<!DOCTYPE html><html><head></head><body><p>x</p></body></html>", "/print", "abc123");
		Assert.Contains("<p>x</p></form><script nonce=\"abc123\">", page);
		Assert.Contains("i.name===t.name)i.value=t.value", page);
		Assert.EndsWith("</script></body></html>", page);
	}
}

/// <summary>The legacy importer keeps which fields the user fills in.</summary>
public sealed class WipEntryImportTests : IDisposable
{
	private readonly TempAssets _assets = new();

	public void Dispose() => _assets.Dispose();

	private LegacyImportResult Import(string fields) => new LegacyFormImporter(_assets.Store).Import(
		"<html><body><section class=\"form-page\">" + fields + "</section></body></html>");

	[Fact]
	public void A_manual_field_is_marked_and_counted()
	{
		var result = Import(
			"<span class=\"abs field\" data-field=\"DAY\" data-maxlen=\"2\" data-entry=\"manual\" style=\"left:10pt\"></span>" +
			"<span class=\"abs field\" data-field=\"POLICYNUM\" data-maxlen=\"12\" data-entry=\"system\" style=\"left:10pt\"></span>" +
			"<span class=\"abs field\" data-field=\"TELNUM\" data-entry=\"constant\" style=\"left:10pt\"></span>");
		Assert.Equal(3, result.Fields);
		Assert.Equal(1, result.ManualFields);
		Assert.Contains("<span class=\"abs field\" data-legacy-field=\"DAY\" data-entry=\"manual\" data-maxlen=\"2\"", result.Html);
		Assert.Contains("<span class=\"abs field\" data-legacy-field=\"POLICYNUM\" data-maxlen=\"12\" style", result.Html);
		Assert.Single(System.Text.RegularExpressions.Regex.Matches(result.Html, "data-entry"));
	}

	[Theory]
	[InlineData("MANUAL")]
	[InlineData("manual\" onclick=\"x")]
	public void Only_the_exact_value_is_kept(string entry)
	{
		var result = Import($"<span class=\"abs field\" data-field=\"F\" data-entry=\"{entry.Replace("\"", "&quot;")}\" style=\"left:1pt\"></span>");
		Assert.Equal(0, result.ManualFields);
		Assert.DoesNotContain("data-entry", result.Html);
		Assert.DoesNotContain("onclick", result.Html);
	}

	[Fact]
	public void A_check_box_is_not_an_input()
	{
		var result = Import("<span class=\"abs field\" data-field=\"CHK\" data-kind=\"checkbox\" data-entry=\"manual\" style=\"left:1pt\"></span>");
		Assert.Equal(0, result.ManualFields);
		Assert.DoesNotContain("data-entry", result.Html);
	}

	[Fact]
	public void A_landscape_page_stays_landscape()
	{
		var result = new LegacyFormImporter(_assets.Store).Import(
			"<html><body><section class=\"form-page\"></section><section class=\"form-page\" data-orient=\"landscape\"></section>" +
			"<section class=\"form-page\" data-orient=\"sideways\"></section></body></html>");
		Assert.Equal("<section class=\"form-page\"></section><section class=\"form-page form-page-landscape\"></section><section class=\"form-page\"></section>", result.Html);
	}

	[Fact]
	public void Lengths_keep_their_precision()
	{
		var result = Import("<span class=\"abs\" style=\"left:292.003pt;top:10px;width:0.015625px\">x</span>");
		Assert.Contains("left:389.337333px;top:10px;width:0.015625px;", result.Html);
	}

	[Fact]
	public void A_text_area_keeps_its_lines_runs_and_field_inline()
	{
		var result = Import(
			"<div class=\"abs flow-area\" style=\"left:40.015625px;top:80pt;width:300px;color:red\">" +
			"<div class=\"flow\" style=\"margin-left:0px;margin-top:0px;left:9px\">" +
			"<span class=\"run\" data-fid=\"1\" style=\"margin-top:1.421875px;width:90pt;left:5pt;font-size:9pt;line-height:9.6pt;letter-spacing:-0.1pt\">limit of $</span>" +
			"<span class=\"field\" data-field=\"LIMIT\" data-maxlen=\"9\" data-entry=\"manual\" data-fid=\"2\" style=\"min-width:6pt;max-width:180px;font-size:9pt\"></span>" +
			"<span class=\"run\" style=\"margin-left:3pt;width:60pt;font-size:9pt\"> {{ for }} each</span>" +
			"<img class=\"img\" src=\"x\" onerror=\"alert(1)\">" +
			"</div>" +
			"<div class=\"flow\" style=\"margin-left:12px;margin-top:-1.5px\"><span class=\"run\" style=\"width:40px\">next</span></div>" +
			"<p>stray</p>" +
			"</div>");
		Assert.Equal(1, result.Fields);
		Assert.Equal(1, result.ManualFields);
		Assert.Equal(3, result.Texts);
		Assert.Equal(2, result.Skipped);
		Assert.StartsWith("<section class=\"form-page\"><div class=\"abs flow-area\" style=\"position:absolute;left:40.015625px;top:106.666667px;width:300px;\">" +
			"<div class=\"flow\" style=\"margin-left:0px;margin-top:0px;\">" +
			"<span class=\"run\" style=\"margin-top:1.421875px;width:120px;font-size:9pt;line-height:9.6pt;letter-spacing:-0.1pt;\">limit of $</span>" +
			"<span class=\"field\" data-legacy-field=\"LIMIT\" data-entry=\"manual\" data-maxlen=\"9\" style=\"min-width:8px;max-width:180px;font-size:9pt;\"></span>" +
			"<span class=\"run\" style=\"margin-left:4px;width:80px;font-size:9pt;\">", result.Html);
		Assert.Contains("</div><div class=\"flow\" style=\"margin-left:12px;margin-top:-1.5px;\"><span class=\"run\" style=\"width:40px;\">next</span></div></div>", result.Html);
		Assert.DoesNotContain("{{", result.Html);
		Assert.DoesNotContain("onerror", result.Html);
		Assert.DoesNotContain("stray", result.Html);
		Assert.EndsWith("</div></section>", result.Html);
	}
}

/// <summary>Manual fields in the designer: bound to what the user types, exported as the input / value switch.</summary>
[Collection("Isolated designer")]
public sealed class WipEntryDesignerTests(IsolatedDesignerFixture fixture)
{
	private const string Field = "grapesjs.editors[0].getWrapper().findType('legacy-field')[0]";

	private IPage Page => fixture.Page;

	private Task<T> EvalAsync<T>(string script) => Page.EvaluateExpressionAsync<T>(script);

	private Task LoadAsync(string entry) => Page.EvaluateFunctionAsync(
		"h => { const e = grapesjs.editors[0]; e.select(null); e.setComponents(h); e.setStyle(''); }",
		"<section class=\"form-page\"><span class=\"abs field\" data-legacy-field=\"EFF DATE\" data-maxlen=\"8\"" + entry +
		" style=\"position:absolute;left:10px;top:10px;width:80px;height:16px\"></span></section>");

	[Fact]
	public async Task A_manual_field_exports_an_input_while_filling_in_and_the_value_when_printed()
	{
		await LoadAsync(" data-entry=\"manual\"");
		Assert.Equal("entry.EFF_DATE", await EvalAsync<string>(Field + ".get('field')"));
		var html = await EvalAsync<string>("grapesjs.editors[0].getHtml()");
		Assert.Contains("data-entry=\"manual\"", html);
		Assert.Contains("{% if interactive %}<input class=\"wip-input\" name=\"EFF_DATE\" maxlength=\"8\" value=\"{{ entry.EFF_DATE }}\">{% else %}{{ entry.EFF_DATE }}{% endif %}", html);
		// not a binding problem and not a field still to map
		Assert.False(await EvalAsync<bool>(Field + ".getEl().classList.contains('binding-bad')"));
		Assert.Equal("\u270e EFF DATE", await EvalAsync<string>(Field + ".getEl().textContent"));
	}

	[Fact]
	public async Task Filled_in_by_user_can_be_switched_off_and_on()
	{
		await LoadAsync(" data-entry=\"manual\"");
		await Page.EvaluateExpressionAsync(Field + ".set('entry', '')");
		Assert.Equal("", await EvalAsync<string>(Field + ".get('field')"));
		var html = await EvalAsync<string>("grapesjs.editors[0].getHtml()");
		Assert.DoesNotContain("data-entry", html);
		Assert.DoesNotContain("interactive", html);

		await Page.EvaluateExpressionAsync(Field + ".set('entry', 'manual')");
		Assert.Equal("entry.EFF_DATE", await EvalAsync<string>(Field + ".get('field')"));
		Assert.Contains("name=\"EFF_DATE\"", await EvalAsync<string>("grapesjs.editors[0].getHtml()"));
	}

	[Fact]
	public async Task Mapping_a_manual_field_to_the_model_makes_it_a_policy_field()
	{
		await LoadAsync(" data-entry=\"manual\"");
		await Page.EvaluateExpressionAsync(Field + ".set('field', 'policy.number')");
		Assert.Equal("", await EvalAsync<string>(Field + ".get('entry')"));
		var html = await EvalAsync<string>("grapesjs.editors[0].getHtml()");
		Assert.Contains("{{ policy.number }}", html);
		Assert.DoesNotContain("data-entry", html);
	}

	[Fact]
	public async Task Other_fields_are_unchanged()
	{
		await LoadAsync("");
		Assert.Equal("", await EvalAsync<string>(Field + ".get('field')"));
		Assert.DoesNotContain("interactive", await EvalAsync<string>("grapesjs.editors[0].getHtml()"));
	}

	[Fact]
	public async Task A_text_area_moves_as_one_with_its_field_inline()
	{
		await Page.EvaluateFunctionAsync(
			"h => { const e = grapesjs.editors[0]; e.select(null); e.setComponents(h); e.setStyle(''); }",
			"<section class=\"form-page\"><div class=\"abs flow-area\" style=\"position:absolute;left:40px;top:80px;width:300px;\">" +
			"<div class=\"flow\" style=\"margin-left:0px;margin-top:0px;\">" +
			"<span class=\"run\" style=\"width:120px;font-size:9pt;\">limit of $</span>" +
			"<span class=\"field\" data-legacy-field=\"LIMIT\" data-entry=\"manual\" data-maxlen=\"9\" style=\"min-width:8px;max-width:180px;font-size:9pt;\"></span>" +
			"<span class=\"run\" style=\"width:80px;font-size:9pt;\"> for each</span></div></div></section>");
		var types = await EvalAsync<string[]>("grapesjs.editors[0].getWrapper().find('.flow')[0].components().map(c => c.get('type'))");
		Assert.Equal(["legacy-run", "legacy-field", "legacy-run"], types);
		Assert.Equal("legacy-flow-line", await EvalAsync<string>("grapesjs.editors[0].getWrapper().find('.flow')[0].get('type')"));
		Assert.Equal("legacy-flow", await EvalAsync<string>("grapesjs.editors[0].getWrapper().find('.flow-area')[0].get('type')"));
		Assert.False(await EvalAsync<bool>("grapesjs.editors[0].getWrapper().find('.flow')[0].get('draggable')"));
		Assert.False(await EvalAsync<bool>(Field + ".get('draggable')"));
		var html = await EvalAsync<string>("grapesjs.editors[0].getHtml()");
		Assert.Contains("<span data-legacy-field=\"LIMIT\" data-entry=\"manual\" data-maxlen=\"9\" id=\"", html);
		Assert.Contains("{% if interactive %}<input class=\"wip-input\" name=\"LIMIT\" maxlength=\"9\" value=\"{{ entry.LIMIT }}\">{% else %}{{ entry.LIMIT }}{% endif %}</span><span", html);
	}
}
