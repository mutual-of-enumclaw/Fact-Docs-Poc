using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FaCT.DocDesigner.POC.Legacy;

/// <summary>
/// Policies in the Common Data Model shape (fact-commercial-api <c>GET api/policy/{number}</c>), saved as <c>{number}.json</c>
/// (e.g. by the read-only CDM harness). Real policy data: the folder is App_Data, which git ignores.
/// </summary>
public sealed partial class PolicyStore(string root)
{
	public static bool IsValidNumber(string? number) => number is not null && PolicyNumber().IsMatch(number);

	public IReadOnlyList<string> List() => Directory.Exists(root)
		? Directory.EnumerateFiles(root, "*.json").Select(Path.GetFileNameWithoutExtension).OfType<string>().Where(IsValidNumber).Order().ToList()
		: [];

	public async Task<JsonObject?> GetAsync(string number)
	{
		if (!IsValidNumber(number)) return null;
		var path = Path.Combine(root, number + ".json");
		return File.Exists(path) ? JsonNode.Parse(await File.ReadAllTextAsync(path)) as JsonObject : null;
	}

	// Symbol (3) + policy number (7) + module (2), as Point keys it: CPP000348000.
	[GeneratedRegex("^[A-Z0-9]{3}[0-9]{9}$")]
	private static partial Regex PolicyNumber();
}

/// <summary>
/// The rules that fill a converted WIP form's policy fields from the CDM, by edition and Documaker field name
/// (Legacy/wip-field-rules.json, generated from the DocProd DDT rules by tools/wip_field_rules.py).
/// </summary>
public sealed class LegacyFieldRules
{
	private readonly Lazy<(Dictionary<string, Dictionary<string, JsonObject>> Fields, Dictionary<string, FormLayout> Layouts)> _rules;

	public LegacyFieldRules(string path)
	{
		_rules = new(() =>
		{
			var byEdition = new Dictionary<string, Dictionary<string, JsonObject>>(StringComparer.OrdinalIgnoreCase);
			var layouts = new Dictionary<string, FormLayout>(StringComparer.OrdinalIgnoreCase);
			if (!File.Exists(path)) return (byEdition, layouts);
			foreach (var (edition, fields) in JsonNode.Parse(File.ReadAllText(path))!.AsObject())
			{
				byEdition[edition] = fields!.AsObject().Where(f => f.Value is JsonObject && f.Key != "$form")
					.ToDictionary(f => f.Key, f => f.Value!.AsObject(), StringComparer.Ordinal);
				if (fields["$form"] is JsonObject form)
				{
					var images = (form["images"] as JsonArray ?? []).OfType<JsonObject>()
						.Select(i => new FormImage(i["name"]!.GetValue<string>(), i["pages"]?.GetValue<int>() ?? 0)).ToList();
					var overflow = form["overflow"] is JsonObject o
						? new FormOverflow(o["per"]?.GetValue<int>() ?? 0, o["first"]?.GetValue<int>() ?? 0, o["image"]?.GetValue<string>())
						: null;
					layouts[edition] = new FormLayout(images, overflow);
				}
			}
			return (byEdition, layouts);
		});
	}

	/// <summary>The rules for a template named like its edition ("CP1230-0695"), or null.</summary>
	public IReadOnlyDictionary<string, JsonObject>? For(string edition) => _rules.Value.Fields.GetValueOrDefault(edition);

	/// <summary>The edition's page images and DocProd overflow; <see cref="FormLayout.None"/> when not known.</summary>
	public FormLayout Layout(string edition) => _rules.Value.Layouts.GetValueOrDefault(edition) ?? FormLayout.None;
}

/// <summary>A page image of a Documaker form (FORM.DAT) and how many pages of the template it is.</summary>
public sealed record FormImage(string Name, int Pages);

/// <summary>
/// DocProd overflow (SETRCPTB, occurrence flag on): the form, or one image of it, repeats for the schedule's records,
/// <paramref name="Per"/> records a copy (0: one a copy) after <paramref name="First"/> records on the first image.
/// </summary>
public sealed record FormOverflow(int Per, int First, string? Image);

/// <summary>A Documaker form's page images in order, and how DocProd overflows it (null: one copy, whatever the records).</summary>
public sealed record FormLayout(IReadOnlyList<FormImage> Images, FormOverflow? Overflow)
{
	public static readonly FormLayout None = new([], null);

	/// <summary>The key for every page when the form's images aren't known.</summary>
	public const string AllPages = "*";

	public IReadOnlyList<string> ImageNames => Images.Count > 0 ? Images.Select(i => i.Name).ToList() : [AllPages];
}

/// <summary>
/// The values DocProd would print for one policy on one form: one entry per copy of the form, each holding one set of values
/// per copy of each page image (an overflow image may have none, one or several).
/// </summary>
public sealed class LegacyFormValues(IReadOnlyList<IReadOnlyDictionary<string, IReadOnlyList<LegacyFieldResolver.Result>>> copies)
{
	public IReadOnlyList<IReadOnlyDictionary<string, IReadOnlyList<LegacyFieldResolver.Result>>> Copies { get; } = copies;

	/// <summary>The first page's values (the header fields every copy repeats).</summary>
	public IReadOnlyDictionary<string, string> First =>
		Copies.SelectMany(c => c.Values).FirstOrDefault(pages => pages.Count > 0)?[0].Values ?? new Dictionary<string, string>();

	public HashSet<string> Multiline => Copies.SelectMany(c => c.Values).SelectMany(p => p).SelectMany(r => r.Multiline).ToHashSet();

	/// <summary>[ { "IMAGE": [ { field: text }, ... ] }, ... ]: what the bound template loops over.</summary>
	public JsonArray ToJson() => new(Copies.Select(copy => (JsonNode)new JsonObject(copy.Select(image =>
		KeyValuePair.Create<string, JsonNode?>(image.Key, new JsonArray(image.Value.Select(page =>
			(JsonNode)new JsonObject(page.Values.Select(v => KeyValuePair.Create<string, JsonNode?>(v.Key, v.Value)))).ToArray()))))).ToArray());
}

/// <summary>
/// Works out what DocProd would print in each policy field of a WIP form, from the policy's CDM JSON. Each rule names where the
/// value comes from (a policy value, row N of a coverage / interest / EZ capture schedule, ...) and how DocProd formats it.
/// </summary>
public static partial class LegacyFieldResolver
{
	public sealed record Result(Dictionary<string, string> Values, HashSet<string> Multiline);

	/// <summary>
	/// What DocProd prints for the policy on each copy of the form. Without overflow: one copy, each image once. Form overflow
	/// (CG 20 18: one additional insured a copy; CP 12 30 A: 22 premises a copy): the form repeats for the schedule's records.
	/// Image overflow (CP 12 18 10 12: three loss payees on the first page, five on each schedule page): the first image
	/// takes the first records and the overflow image repeats for the rest, appearing only when there are more. Fields outside
	/// the schedule print the same on every copy.
	/// </summary>
	public static LegacyFormValues ResolveForm(JsonObject policy, IReadOnlyDictionary<string, JsonObject> rules, FormLayout layout)
	{
		var data = new Policy(policy);
		var images = layout.ImageNames;
		Result Page(int offset, int perCopy) => Resolve(data, rules, offset, perCopy);
		IReadOnlyDictionary<string, IReadOnlyList<Result>> Each(Func<string, IReadOnlyList<Result>> pages) =>
			images.ToDictionary(image => image, pages, StringComparer.Ordinal);

		if (layout.Overflow is not { } overflow)
			return new([Each(_ => [Page(0, 0)])]);

		var per = Math.Max(1, overflow.Per);
		var records = Records(data, rules);
		if (overflow.Image is not { } repeating || !images.Contains(repeating))
		{
			var copies = Math.Max(1, (records + per - 1) / per);
			return new(Enumerable.Range(0, copies).Select(copy => Each(_ => [Page(copy * per, per)])).ToList());
		}

		var first = Math.Max(0, overflow.First);
		var extra = (Math.Max(0, records - first) + per - 1) / per;
		return new([Each(image => image == repeating
			? Enumerable.Range(0, extra).Select(copy => Page(first + copy * per, per)).ToList()
			: [Page(0, first)])]);
	}

	public static Result Resolve(JsonObject policy, IReadOnlyDictionary<string, JsonObject> rules) => Resolve(new Policy(policy), rules, 0, 0);

	// The records the form's schedule runs through: the most any of its fields' rules selects.
	private static int Records(Policy data, IReadOnlyDictionary<string, JsonObject> rules) =>
		rules.Values.Where(r => r["schedule"] is not null).Select(r => Kind(r) switch
		{
			"coverage" or "building" => data.Coverages(r).Count(),
			"interest" or "interestMark" => data.Interests(r).Count(),
			"formLocation" => data.Forms(Str(r["formCode"])).Count(),
			"ez" => data.DataCapture(Str(r["formCode"])).Count(),
			"scheduledItem" => data.ScheduledItems(r).Count(),
			_ => 0,
		}).DefaultIfEmpty(0).Max();

	// offset: the schedule's records printed before this page; perCopy: the records this page holds (0: no limit). A
	// schedule field's row N is record offset + N; on a page holding one record, DESC1..DESC4 are lines of that record.
	private static Result Resolve(Policy data, IReadOnlyDictionary<string, JsonObject> rules, int offset, int perCopy)
	{
		var values = new Dictionary<string, string>(StringComparer.Ordinal);
		var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		var multiline = new HashSet<string>(StringComparer.Ordinal);

		void Store(string field, string value)
		{
			if (field.StartsWith('>'))
			{
				variables[VariableName(field)] = value; // a hidden DocProd variable: templates read it, it never prints
				return;
			}
			values[field] = value;
			variables.TryAdd(field.Replace(" ", string.Empty), value);
		}

		foreach (var (field, rule) in rules)
		{
			if (Kind(rule) == "template") continue;
			var row = Math.Max(1, rule["row"]?.GetValue<int>() ?? 1);
			var index = rule["schedule"] is null ? row - 1 : offset + (perCopy > 0 ? Math.Min(row, perCopy) : row) - 1;
			Store(field, Evaluate(data, rule, index));
			if (rule["multiline"]?.GetValue<bool>() == true) multiline.Add(field);
		}
		// Templates can use other templates' results: a second pass settles them.
		for (var pass = 0; pass < 2; pass++)
		{
			foreach (var (field, rule) in rules.Where(r => Kind(r.Value) == "template"))
			{
				Store(field, Expand(rule["text"]?.GetValue<string>() ?? string.Empty, variables));
			}
		}
		return new Result(values.Where(v => v.Value.Length > 0).ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal), multiline);
	}

	// ">XLOC1" and "> CLASS1" are DocProd variables LOC1 and CLASS1: ">" hides the field, the next character is a flag.
	private static string VariableName(string field) => field.Length > 2 ? field[2..].Replace(" ", string.Empty) : field.TrimStart('>');

	private static string Kind(JsonObject rule) => rule["kind"]?.GetValue<string>() ?? string.Empty;

	// "<<CLASS1>> - <<DESC1>>" / "{Prem1}": DocProd prints nothing when the first value it composes is empty.
	private static string Expand(string text, IReadOnlyDictionary<string, string> variables)
	{
		var names = Placeholder().Matches(text).Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).ToList();
		if (names.Count == 0 || string.IsNullOrEmpty(variables.GetValueOrDefault(names[0].Replace(" ", string.Empty)))) return string.Empty;
		return Placeholder().Replace(text, m => variables.GetValueOrDefault((m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Replace(" ", string.Empty)) ?? string.Empty).Trim();
	}

	// row: the zero-based record the field reads (row N of the page's schedule, after the records earlier copies printed).
	private static string Evaluate(Policy data, JsonObject rule, int row)
	{
		switch (Kind(rule))
		{
			case "scalar":
				return Scalar(data, rule);
			case "coverage":
			{
				var item = data.Coverages(rule).ElementAtOrDefault(row);
				return item is null ? string.Empty : Format(Prop(item, Str(rule["prop"])), rule);
			}
			case "building":
			{
				var item = data.Coverages(rule).ElementAtOrDefault(row);
				if (item is null) return string.Empty;
				var building = data.Building(Int(item["riskLocationNumber"]), Int(item["riskSubLocationNumber"]));
				return building is null ? string.Empty : Format(building[Str(rule["prop"])], rule);
			}
			case "interest":
			{
				var interest = data.Interests(rule).ElementAtOrDefault(row);
				if (interest is null) return string.Empty;
				return Str(rule["prop"]) == "addressBlock" ? BlockLine(AddressBlock(Str(interest["name"]), Str(interest["optional"]), interest["address"]?[0]), rule) : Format(interest[Str(rule["prop"])], rule);
			}
			case "interestMark":
			{
				var interest = data.Interests(rule).ElementAtOrDefault(row);
				return interest is null ? string.Empty : Mark(rule, Str(interest["interestCode"]), true);
			}
			case "formLocation":
				return Format(data.Forms(Str(rule["formCode"])).ElementAtOrDefault(row)?[Str(rule["prop"])], rule);
			case "ez":
			{
				var entry = data.DataCapture(Str(rule["formCode"])).ElementAtOrDefault(row);
				if (entry is null) return string.Empty;
				return rule["slot"] is { } slot ? Str(entry["values"]?[Str(slot)]) : Format(entry[Str(rule["prop"])], rule);
			}
			case "scheduledItem":
			{
				var item = data.ScheduledItems(rule).ElementAtOrDefault(row);
				// The CDM joins the item's description columns; it prints in the first one.
				return item is null || (rule["part"]?.GetValue<int>() ?? 0) > 0 ? string.Empty : Str(item["description"]);
			}
			default:
				return string.Empty;
		}
	}

	private static string Scalar(Policy data, JsonObject rule)
	{
		var p = data.Root;
		var insured = data.Party("InsuredParty");
		var agency = data.Party("AgencyParty");
		var value = Str(rule["value"]) switch
		{
			"policyNumber" => PolicyNumber(Str(p["number"])),
			"effectiveDate" => Format(p["effectiveDate"], rule, defaultDate: true),
			"expirationDate" => Format(p["expirationDate"], rule, defaultDate: true),
			"transactionEffectiveDate" => Format(p["transactionEffectiveDate"], rule, defaultDate: true),
			"agentPolicyNumber" => Str(p["agentPolicyNumber"]),
			"companyName" => Str(data.Party("InsuranceCompanyParty")?["fullName"]),
			"insuredName" => Str(insured?["fullName"]),
			"insuredNameLine2" => Str(insured?["nameLine2"]),
			"insuredDba" => Str(insured?["dba"]),
			"insuredCityState" => string.Join(" ", new[] { Str(insured?["address"]?[0]?["city"]), Str(insured?["address"]?[0]?["state"]) }.Where(s => s.Length > 0)),
			"insuredZip" => Str(insured?["address"]?[0]?["zipCode"]),
			"insuredAddressBlock" => BlockLine(AddressBlock(string.Empty, string.Empty, insured?["address"]?[0], extended: true), rule),
			"agentNumber" => Str(agency?["agencyCode"]),
			"agentName" => Str(agency?["fullName"]),
			"agentAddressBlock" => BlockLine(AddressBlock(Str(agency?["fullName"]), string.Empty, agency?["address"]?[0], extended: true), rule),
			"changeNumber" => Str(data.LatestAmendment?["number"]),
			"premiumChange" => Format(data.LatestAmendment?["netPremium"], rule),
			_ => string.Empty,
		};
		return rule["max"] is { } max && value.Length > max.GetValue<int>() ? value[..max.GetValue<int>()].TrimEnd() : value;
	}

	// DocProd concat SYMBOL,3,POLICY0NUM,7,MODULE,2 prints "CPP 0003871 00".
	private static string PolicyNumber(string number) =>
		number.Length == 12 ? $"{number[..3]} {number[3..10]} {number[10..]}" : number;

	private static string AddressBlock(string name, string optional, JsonNode? address, bool extended = false)
	{
		var lines = new List<string> { name, optional, Str(address?["addressLine"]) };
		if (extended) lines.Add(Str(address?["extendedAddressLine"]));
		lines.Add(string.Join(" ", new[] { Str(address?["city"]), Str(address?["state"]), Zip(Str(address?["zipCode"])) }.Where(s => s.Length > 0)));
		return string.Join("\n", lines.Select(l => l.Trim()).Where(l => l.Length > 0));
	}

	// As CusSetAddr prints a ZIP: ZIP+4 as 98123-4567; XXXXX (a foreign address) not at all.
	private static string Zip(string zip)
	{
		var digits = zip.Replace(" ", string.Empty);
		if (digits.StartsWith("XXXXX", StringComparison.OrdinalIgnoreCase)) return string.Empty;
		return digits.Length > 5 && digits[5] != '-' && char.IsDigit(digits[0]) ? $"{digits[..5]}-{digits[5..]}" : digits;
	}

	// DocProd's CusSetAddr fills a field and the one-line fields after it, one non-blank address line each ("line" of "of");
	// lines left over when the fields run out don't print.
	private static string BlockLine(string block, JsonObject rule)
	{
		var lines = block.Split('\n');
		var line = rule["line"]?.GetValue<int>() ?? 0;
		return line < lines.Length ? lines[line] : string.Empty;
	}

	private static string Mark(JsonObject rule, string value, bool present)
	{
		if (rule["mark"] is not JsonObject marks || !present) return string.Empty;
		return Str(marks[value.Trim()]) is { Length: > 0 } text ? text : Str(marks["*"]);
	}

	private static JsonNode? Prop(JsonObject item, string prop) => item[prop];

	private static string Format(JsonNode? node, JsonObject rule, bool defaultDate = false)
	{
		if (node is null) return string.Empty;
		var fmt = rule["fmt"] as JsonObject;
		var type = Str(fmt?["type"]);
		if (rule["mark"] is JsonObject)
		{
			var present = node.GetValueKind() switch
			{
				JsonValueKind.True => true,
				JsonValueKind.False => false,
				_ => Str(node).Length > 0,
			};
			return Mark(rule, Str(node), present);
		}
		if (type == "date" || (defaultDate && type.Length == 0))
		{
			return DateTime.TryParse(Str(node), CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
				? date.ToString(Str(fmt?["pattern"]) is { Length: > 0 } pattern ? pattern : "MM/dd/yyyy", CultureInfo.InvariantCulture).ToUpperInvariant()
				: string.Empty;
		}
		if (type == "number" && decimal.TryParse(Str(node), NumberStyles.Any, CultureInfo.InvariantCulture, out var number))
		{
			var decimals = fmt!["decimals"]?.GetValue<int>() ?? 0;
			var text = Math.Abs(number).ToString((fmt["commas"]?.GetValue<bool>() == true ? "N" : "F") + decimals, CultureInfo.InvariantCulture);
			return (number < 0 ? "-" : string.Empty) + (fmt["dollar"]?.GetValue<bool>() == true ? "$" : string.Empty) + text;
		}
		var plain = node.GetValueKind() switch
		{
			JsonValueKind.Number => node.GetValue<decimal>().ToString("0.##########", CultureInfo.InvariantCulture),
			JsonValueKind.True => "X",
			JsonValueKind.False => string.Empty,
			_ => Str(node),
		};
		return type == "upper" ? plain.ToUpperInvariant() : plain;
	}

	private static string Str(JsonNode? node) => node switch
	{
		null => string.Empty,
		JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>().Trim(),
		JsonValue v => v.ToJsonString().Trim('"'),
		_ => string.Empty,
	};

	private static int Int(JsonNode? node) => int.TryParse(Str(node), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

	// Comparable text for a filter: codes trimmed and upper-case, numbers without trailing zeros, booleans true/false.
	private static string Key(JsonNode? node) => node?.GetValueKind() switch
	{
		JsonValueKind.Number => node.GetValue<decimal>().ToString("0.##########", CultureInfo.InvariantCulture),
		JsonValueKind.True => "true",
		JsonValueKind.False => "false",
		_ => Str(node).ToUpperInvariant(),
	};

	/// <summary>The policy's collections, in the order DocProd reads the matching extract records.</summary>
	private sealed class Policy(JsonObject root)
	{
		public JsonObject Root { get; } = root;

		private List<JsonObject>? _coverages;

		private static IEnumerable<JsonObject> Objects(JsonNode? array) => array is JsonArray a ? a.OfType<JsonObject>() : [];

		private List<JsonObject> AllCoverages() => _coverages ??= Objects(Root["lines"]).SelectMany(l => Objects(l["coverages"]))
			.Concat(Objects(Root["insuredAssets"]).SelectMany(a => Objects(a["coverages"])))
			// ASBYCPP key order: line, premises, building, unit, coverage, sequence
			.OrderBy(c => Str(c["insuranceLineCode"])).ThenBy(c => Int(c["riskLocationNumber"])).ThenBy(c => Int(c["riskSubLocationNumber"]))
			.ThenBy(c => Int(c["insuredAssetNumber"])).ThenBy(c => Str(c["code"])).ThenBy(c => Int(c["coverageSequence"]))
			.ToList();

		public IEnumerable<JsonObject> Coverages(JsonObject rule)
		{
			var codes = Set(rule["codes"]);
			var lines = Set(rule["lines"]);
			var where = rule["where"] as JsonObject;
			return AllCoverages().Where(c =>
				(codes.Count == 0 || codes.Contains(Key(c["code"])))
				&& (lines.Count == 0 || lines.Contains(Key(c["insuranceLineCode"])))
				&& (where is null || where.All(w => w.Value is not JsonArray allowed
					|| w.Key.Split('|').Any(prop => c[prop] is { } value && allowed.Any(a => Key(a) == Key(value))))));
		}

		public IEnumerable<JsonObject> ScheduledItems(JsonObject rule) =>
			Coverages(rule).SelectMany(c => Objects(c["scheduledItems"]))
				.Where(i => Key(i["itemCode"]) == Key(rule["itemCode"]));

		public IEnumerable<JsonObject> Interests(JsonObject rule)
		{
			var codes = Set(rule["useCodes"]);
			// PMSP1200 key order: use code, unit, description sequence
			return Objects(Root["parties"]).Where(p => Str(p["$type"]) == "AdditionalInterestsParty"
					&& (codes.Count == 0 || codes.Contains(Key(p["interestCode"]))))
				.OrderBy(p => Str(p["interestCode"])).ThenBy(p => Int(p["insuredAssetNumber"])).ThenBy(p => Int(p["sequence"]));
		}

		public JsonObject? Party(string type) => Objects(Root["parties"]).FirstOrDefault(p => Str(p["$type"]) == type);

		public JsonObject? LatestAmendment => Objects(Root["amendments"]).OrderByDescending(a => Int(a["number"])).FirstOrDefault();

		public JsonObject? Building(int premises, int building) =>
			Objects(Root["locations"]).Where(l => Int(l["number"]) == premises)
				.SelectMany(l => Objects(l["subLocations"])).FirstOrDefault(s => Int(s["number"]) == building);

		public IEnumerable<JsonObject> Forms(string formCode) =>
			Objects(Root["forms"]).Concat(Objects(Root["lines"]).SelectMany(l => Objects(l["forms"])))
				.Concat(Objects(Root["insuredAssets"]).SelectMany(a => Objects(a["forms"])))
				.Where(f => Key(f["formCode"]) == formCode.ToUpperInvariant())
				.OrderBy(f => Int(f["formSequenceNumber"]));

		public IEnumerable<JsonObject> DataCapture(string formCode) =>
			Objects(Root["dataCaptureEntries"]).Where(e => Key(e["formCode"]) == formCode.ToUpperInvariant())
				.OrderBy(e => Int(e["riskLocationNumber"])).ThenBy(e => Int(e["riskSubLocationNumber"])).ThenBy(e => Int(e["sequence"]));

		private static HashSet<string> Set(JsonNode? node) => node is JsonArray a ? a.Select(Key).ToHashSet() : [];
	}

	[GeneratedRegex(@"<<([^<>]+)>>|\{([^{}]+)\}")]
	private static partial Regex PlaceholderRegex();

	private static Regex Placeholder() => PlaceholderRegex();
}

/// <summary>
/// Puts the policy values into a converted WIP form: every empty Documaker field (one DocProd fills from the policy) prints
/// <c>legacy["NAME"]</c> from the data. The values stay data, so Liquid HTML-encodes them like any other value. The pages
/// repeat the way DocProd prints them: <c>legacy_forms</c> holds each copy of the form, and each copy the values of each
/// copy of each page image, so the loops are <c>{% for form in legacy_forms %}</c> and, per image,
/// <c>{% for legacy in form["IMAGE"] %}</c> (<c>forloop.index</c> / <c>forloop.length</c> number them).
/// </summary>
public static partial class LegacyFieldBinding
{
	public static string Bind(string templateHtml, ISet<string>? multiline = null, FormLayout? layout = null)
	{
		var bound = BindFields(templateHtml, multiline);
		if (layout is null) return bound;

		// The template's pages are the images' pages in FORM.DAT order; when they don't add up, every page is the first image.
		var starts = FormPage().Matches(bound).Select(m => m.Index).ToList();
		var pagesPerImage = layout.Images.Select(i => i.Pages).ToList();
		var groups = new List<(string Image, string Html)>();
		var html = new System.Text.StringBuilder(starts.Count > 0 ? bound[..starts[0]] : string.Empty).Append("{% for form in legacy_forms %}");
		if (starts.Count > 0 && pagesPerImage.Count > 0 && pagesPerImage.Sum() == starts.Count)
		{
			var page = 0;
			foreach (var image in layout.Images)
			{
				var from = starts[page];
				page += image.Pages;
				var to = page < starts.Count ? starts[page] : bound.Length;
				groups.Add((image.Name, bound[from..to]));
			}
		}
		else
		{
			groups.Add((layout.ImageNames[0], starts.Count > 0 ? bound[starts[0]..] : bound));
		}
		foreach (var (image, pages) in groups)
		{
			html.Append("{% for legacy in form[\"").Append(ImageName().IsMatch(image) ? image : FormLayout.AllPages).Append("\"] %}")
				.Append(pages).Append("{% endfor %}");
		}
		return html.Append("{% endfor %}").ToString();
	}

	private static string BindFields(string templateHtml, ISet<string>? multiline) => EmptyField().Replace(templateHtml, m =>
	{
		var name = WebUtility.HtmlDecode(m.Groups["name"].Value);
		// ">" fields are DocProd's hidden variables; a name that can't be a Liquid string stays empty.
		if (name.Length == 0 || name.StartsWith('>') || name.IndexOfAny(['"', '\\', '{', '}', '%']) >= 0) return m.Value;
		var attributes = m.Groups["attrs"].Value;
		if (multiline?.Contains(name) == true)
		{
			attributes = StyleAttribute().IsMatch(attributes)
				? StyleAttribute().Replace(attributes, s => $"style=\"{s.Groups[1].Value.TrimEnd(';')};white-space:pre-line\"", 1)
				: attributes + " style=\"white-space:pre-line\"";
		}
		return $"<{m.Groups["tag"].Value}{attributes}>{{{{ legacy[\"{name}\"] }}}}</{m.Groups["tag"].Value}>";
	});

	[GeneratedRegex("<(?<tag>span|div)(?<attrs>\\s[^>]*?\\bdata-legacy-field=\"(?<name>[^\"]*)\"[^>]*)></\\k<tag>>")]
	private static partial Regex EmptyField();

	[GeneratedRegex("style=\"([^\"]*)\"")]
	private static partial Regex StyleAttribute();

	[GeneratedRegex("<section\\b[^>]*\\bclass=\"form-page\\b")]
	private static partial Regex FormPage();

	[GeneratedRegex("^[A-Za-z0-9_.-]+$")]
	private static partial Regex ImageName();
}
