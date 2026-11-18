using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;

namespace FaCT.DocDesigner.POC.Legacy;

/// <summary>
/// WIP forms: a field the user types in (Documaker "powtype"; designer "Filled in by user") is bound to <c>entry.&lt;name&gt;</c>
/// and the template has both uses in it: <c>{% if interactive %}&lt;input name="name" value="{{ entry.name }}"&gt;{% else %}{{ entry.name }}{% endif %}</c>.
/// Filling in renders it with <c>interactive: true</c> inside a form; printing renders the typed values with <c>interactive: false</c>,
/// so the PDF prints them like any other field.
/// </summary>
public static partial class WipEntries
{
	public const int MaxEntries = 1000;
	public const int MaxValueLength = 2000;

	/// <summary>The policy data with "interactive" set and, when given, the typed values as "entry" (replacing any example ones).</summary>
	public static JsonElement Data(JsonElement policy, bool interactive, IReadOnlyDictionary<string, string>? entries)
	{
		var data = policy.ValueKind == JsonValueKind.Object ? JsonNode.Parse(policy.GetRawText())!.AsObject() : new JsonObject();
		data["interactive"] = interactive;
		if (entries is not null)
		{
			var entry = new JsonObject();
			foreach (var (key, value) in entries)
			{
				entry[key] = value;
			}
			data["entry"] = entry;
		}
		else if (data["entry"] is not JsonObject)
		{
			data["entry"] = new JsonObject();
		}
		return JsonSerializer.SerializeToElement(data);
	}

	/// <summary>
	/// The data with the policy values of the form's Documaker fields: "legacy_forms" (each copy of the form, by page
	/// image, each copy of that image) and "legacy" (the first page's values).
	/// </summary>
	public static JsonElement WithLegacy(JsonElement data, LegacyFormValues? forms)
	{
		var node = JsonNode.Parse(data.GetRawText())!.AsObject();
		var first = new JsonObject();
		foreach (var (key, value) in forms?.First ?? new Dictionary<string, string>())
		{
			first[key] = value;
		}
		node["legacy"] = first;
		node["legacy_forms"] = forms?.ToJson() ?? [];
		return JsonSerializer.SerializeToElement(node);
	}

	/// <summary>The policies the fill-in page offers, the page to reload with the one picked, and the one shown.</summary>
	public sealed record PolicyPicker(string FillUrl, int Version, IReadOnlyList<string> Policies, string? Selected);

	/// <summary>
	/// The typed values from a posted fill-in form, by input name. A field on several pages has one input per page; the first
	/// one filled in wins. Null and a message when the form isn't one of ours.
	/// </summary>
	public static (Dictionary<string, string>? Entries, string? Error) Read(IFormCollection form)
	{
		if (form.Count > MaxEntries) return (null, $"At most {MaxEntries} fields can be filled in.");
		var entries = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (var (key, values) in form)
		{
			if (!EntryKey().IsMatch(key)) return (null, $"\"{key}\" is not a form field name.");
			var value = values.FirstOrDefault(v => !string.IsNullOrEmpty(v)) ?? string.Empty;
			if (value.Length > MaxValueLength) return (null, $"\"{key}\" is longer than {MaxValueLength} characters.");
			entries[key] = value;
		}
		return (entries, null);
	}

	/// <summary>
	/// The composed document as a page to fill in: its body inside a form that posts to <paramref name="printUrl"/>. A field
	/// on several pages (the same Documaker field) has an input on each; typing in one fills the others, so the page shows
	/// what will print. The script runs under <paramref name="scriptNonce"/> (the page's CSP allows nothing else). With a
	/// <paramref name="picker"/>, the bar offers the loaded policies to fill the form's policy fields from.
	/// </summary>
	public static string FillPage(string composedHtml, string printUrl, string scriptNonce, PolicyPicker? picker = null)
	{
		const string style = "<style>" +
			".wip-bar{position:sticky;top:0;z-index:10;display:flex;gap:12px;align-items:center;padding:8px 16px;background:#00606E;color:#fff;font:14px Arial,sans-serif}" +
			".wip-bar button{font:inherit;padding:4px 14px;border:0;border-radius:3px;background:#fff;color:#00606E;cursor:pointer}" +
			".wip-bar select{font:inherit;padding:3px}.wip-bar .wip-spacer{flex:1}" +
			"body{background:#f3f4f6}.form-page{margin:16px auto;box-shadow:0 1px 3px rgba(0,0,0,.25)}" +
			"@media print{.wip-bar{display:none}body{background:none}.form-page{margin:0;box-shadow:none}}" +
			"</style>";
		const string sync = "document.addEventListener('input',function(e){var t=e.target;" +
			"if(!t.classList||!t.classList.contains('wip-input'))return;" +
			"document.querySelectorAll('input.wip-input').forEach(function(i){if(i!==t&&i.name===t.name)i.value=t.value;});});";
		var form = new StringBuilder();
		if (picker is not null)
		{
			// Its own GET form (outside the fill-in form); the bar's controls join it through form="wip-policy".
			form.Append("<form id=\"wip-policy\" method=\"get\" action=\"").Append(WebUtility.HtmlEncode(picker.FillUrl)).Append("\">")
				.Append("<input type=\"hidden\" name=\"version\" value=\"").Append(picker.Version).Append("\"></form>");
		}
		form.Append("<form class=\"wip-fill\" method=\"post\" accept-charset=\"utf-8\" target=\"_blank\" action=\"")
			.Append(WebUtility.HtmlEncode(printUrl)).Append("\">")
			.Append("<div class=\"wip-bar\"><span>Fill in the highlighted fields, then print.</span><span class=\"wip-spacer\"></span>");
		if (picker is not null)
		{
			form.Append("<label>Policy <select name=\"policy\" form=\"wip-policy\"><option value=\"\">(example data)</option>");
			foreach (var number in picker.Policies)
			{
				var encoded = WebUtility.HtmlEncode(number);
				form.Append("<option value=\"").Append(encoded).Append('"').Append(number == picker.Selected ? " selected" : string.Empty)
					.Append('>').Append(encoded).Append("</option>");
			}
			form.Append("</select></label><button type=\"submit\" form=\"wip-policy\">Load</button>");
		}
		form.Append("<button type=\"submit\">Print PDF</button></div>");
		var html = composedHtml.Replace("</head>", style + "</head>", StringComparison.Ordinal);
		html = BodyStart().Replace(html, m => m.Value + form, 1);
		var end = html.LastIndexOf("</body>", StringComparison.Ordinal);
		var tail = "</form><script nonce=\"" + scriptNonce + "\">" + sync + "</script>";
		return end < 0 ? html + tail : html[..end] + tail + html[end..];
	}

	/// <summary>A fresh nonce for the fill-in page's script.</summary>
	public static string NewNonce() => Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));

	[GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]{0,63}$")]
	private static partial Regex EntryKey();

	[GeneratedRegex("<body[^>]*>")]
	private static partial Regex BodyStart();
}
