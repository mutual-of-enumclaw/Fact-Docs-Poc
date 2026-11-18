using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using FaCT.DocDesigner.POC.Legacy;
using FaCT.DocDesigner.POC.Tests.Clauses;
using UglyToad.PdfPig;

namespace FaCT.DocDesigner.POC.Tests.Forms;

/// <summary>WIP forms filled from a policy: DocProd's field rules evaluated against the policy's Common Data Model JSON.</summary>
public sealed class LegacyPolicyDataTests
{
	// A made-up policy in the CDM shape fact-commercial-api returns (GET api/policy/{number}).
	internal const string PolicyJson = """
	{
	  "$type": "CPPPolicy", "number": "CPP123456700", "effectiveDate": "2026-07-01T00:00:00", "expirationDate": "2027-07-01T00:00:00",
	  "transactionEffectiveDate": "2026-09-15T00:00:00", "lineOfBusinessCode": "CPP", "agentPolicyNumber": "A0000292 C",
	  "parties": [
	    { "$type": "InsuredParty", "fullName": "CASCADE ORCHARD SUPPLY LLC", "dba": "CASCADE FRUIT",
	      "address": [ { "addressLine": "1 ORCHARD RD", "city": "YAKIMA", "state": "WA", "zipCode": "98901" } ] },
	    { "$type": "AdditionalInterestsParty", "interestCode": "1C", "insuredAssetNumber": 1, "sequence": 2, "name": "SECOND BANK",
	      "address": [ { "addressLine": "PO BOX 2", "city": "KENT", "state": "WA", "zipCode": "980311234" } ], "riskLocationNumber": 2, "riskSubLocationNumber": 1 },
	    { "$type": "AdditionalInterestsParty", "interestCode": "1C", "insuredAssetNumber": 1, "sequence": 1, "name": "FIRST BANK", "optional": "ATTN LOANS",
	      "address": [ { "addressLine": "PO BOX 1", "city": "KENT", "state": "WA", "zipCode": "98031" } ], "riskLocationNumber": 1, "riskSubLocationNumber": 1,
	      "propertyDescriptionLine1": "BUILDING", "isSubjectOfCurrentEndorsement": true },
	    { "$type": "AdditionalInterestsParty", "interestCode": "2J", "name": "GL INSURED" }
	  ],
	  "lines": [ { "code": "CF", "coverages": [
	      { "$type": "CommercialFirePEAKCoverage", "code": "PEAK", "insuranceLineCode": "CF", "riskLocationNumber": 3, "riskSubLocationNumber": 1,
	        "coverageSequence": 1, "limit": 25000.0, "fromDate": "2026-11-01", "toDate": "2027-01-15" },
	      { "$type": "CommercialFirePEAKCoverage", "code": "PEAK", "insuranceLineCode": "CF", "riskLocationNumber": 1, "riskSubLocationNumber": 2,
	        "coverageSequence": 1, "limit": 125000.5, "fromDate": "2026-12-01", "toDate": "2027-02-01" },
	      { "$type": "CommercialFireEXPBICoverage", "code": "EXPBI", "insuranceLineCode": "CF", "riskLocationNumber": 1, "riskSubLocationNumber": 1,
	        "utilityServicesWaterSupply": true, "utilityServicesPowerSupply": false, "ordinaryPayrollLimitationDays": 90 } ],
	    "forms": [ { "formCode": "CP1211", "formSequenceNumber": 2, "riskLocationNumber": 4, "riskSubLocationNumber": 2 } ] } ],
	  "locations": [ { "number": 1, "subLocations": [ { "number": 2, "description": "WAREHOUSE" } ] },
	                 { "number": 3, "subLocations": [ { "number": 1, "description": "PACKING SHED" } ] } ],
	  "dataCaptureEntries": [ { "formCode": "BP0430", "sequence": 1, "riskLocationNumber": 2, "values": { "EZTXT30V2": "COOLER" } },
	                          { "formCode": "BP0430", "sequence": 1, "riskLocationNumber": 1, "values": { "EZTXT30V2": "OFFICE" } } ]
	}
	""";

	private static JsonObject Policy => JsonNode.Parse(PolicyJson)!.AsObject();

	private static Dictionary<string, string> Resolve(string rulesJson) =>
		LegacyFieldResolver.Resolve(Policy, JsonNode.Parse(rulesJson)!.AsObject().ToDictionary(r => r.Key, r => r.Value!.AsObject())).Values;

	[Fact]
	public void Header_fields_print_the_way_DocProd_prints_them()
	{
		var values = Resolve("""
		{ "POLNUM": { "kind": "scalar", "value": "policyNumber" },
		  "EFFDATE": { "kind": "scalar", "value": "transactionEffectiveDate", "fmt": { "type": "date", "pattern": "MM/dd/yyyy" } },
		  "EXPDATE": { "kind": "scalar", "value": "expirationDate" },
		  "INSNAME": { "kind": "scalar", "value": "insuredName", "max": 14 },
		  "DBA": { "kind": "scalar", "value": "insuredDba" },
		  "AGENTPOLNUM": { "kind": "scalar", "value": "agentPolicyNumber" } }
		""");
		Assert.Equal("CPP 1234567 00", values["POLNUM"]);
		Assert.Equal("09/15/2026", values["EFFDATE"]);
		Assert.Equal("07/01/2027", values["EXPDATE"]);
		Assert.Equal("CASCADE ORCHAR", values["INSNAME"]);
		Assert.Equal("CASCADE FRUIT", values["DBA"]);
		Assert.Equal("A0000292 C", values["AGENTPOLNUM"]);
	}

	[Fact]
	public void A_schedule_row_reads_the_nth_matching_coverage_in_extract_order()
	{
		var values = Resolve("""
		{ "PREMNO1": { "kind": "coverage", "codes": ["PEAK"], "lines": ["CF"], "prop": "riskLocationNumber", "row": 1 },
		  "LIMIT1": { "kind": "coverage", "codes": ["PEAK"], "prop": "limit", "row": 1, "fmt": { "type": "number", "decimals": 0, "commas": true, "dollar": true } },
		  "FROM DATE1": { "kind": "coverage", "codes": ["PEAK"], "prop": "fromDate", "row": 1, "fmt": { "type": "date", "pattern": "MM/dd/yyyy" } },
		  "PREMNO2": { "kind": "coverage", "codes": ["PEAK"], "prop": "riskLocationNumber", "row": 2 },
		  "LIMIT2": { "kind": "coverage", "codes": ["PEAK"], "prop": "limit", "row": 2, "fmt": { "type": "number", "decimals": 2, "commas": true, "dollar": false } },
		  "PREMNO3": { "kind": "coverage", "codes": ["PEAK"], "prop": "riskLocationNumber", "row": 3 },
		  "COVERED PROPERTY1": { "kind": "building", "codes": ["PEAK"], "prop": "description", "row": 1 },
		  "COVERED PROPERTY2": { "kind": "building", "codes": ["PEAK"], "prop": "description", "row": 2 } }
		""");
		// Premises 1 comes before premises 3 whatever order the API returned them in.
		Assert.Equal("1", values["PREMNO1"]);
		Assert.Equal("$125,001", values["LIMIT1"]);
		Assert.Equal("12/01/2026", values["FROM DATE1"]);
		Assert.Equal("3", values["PREMNO2"]);
		Assert.Equal("25,000.00", values["LIMIT2"]);
		Assert.False(values.ContainsKey("PREMNO3"));
		Assert.Equal("WAREHOUSE", values["COVERED PROPERTY1"]);
		Assert.Equal("PACKING SHED", values["COVERED PROPERTY2"]);
	}

	[Fact]
	public void Filters_and_marks_follow_the_DocProd_printif_rules()
	{
		var values = Resolve("""
		{ "WATER1": { "kind": "coverage", "codes": ["EXPBI"], "prop": "utilityServicesWaterSupply", "where": { "utilityServicesWaterSupply": [true] }, "mark": { "*": "X" } },
		  "POWER1": { "kind": "coverage", "codes": ["EXPBI"], "prop": "utilityServicesPowerSupply", "mark": { "*": "X" } },
		  "DAYS1": { "kind": "coverage", "codes": ["EXPBI"], "prop": "ordinaryPayrollLimitationDays", "where": { "ordinaryPayrollLimitationDays": ["0", "90", "180"] } },
		  "NONE1": { "kind": "coverage", "codes": ["EXPBI"], "prop": "ordinaryPayrollLimitationDays", "where": { "ordinaryPayrollLimitationDays": ["180"] } },
		  "CLAUSE1": { "kind": "interestMark", "useCodes": ["1C", "1D"], "mark": { "1C": "C.2.", "1D": "C.1." }, "row": 1 },
		  "IND1": { "kind": "interest", "useCodes": ["1C"], "prop": "isSubjectOfCurrentEndorsement", "mark": { "*": "*" }, "row": 1 },
		  "IND2": { "kind": "interest", "useCodes": ["1C"], "prop": "isSubjectOfCurrentEndorsement", "mark": { "*": "*" }, "row": 2 } }
		""");
		Assert.Equal("X", values["WATER1"]);
		Assert.False(values.ContainsKey("POWER1"));
		Assert.Equal("90", values["DAYS1"]);
		Assert.False(values.ContainsKey("NONE1"));
		Assert.Equal("C.2.", values["CLAUSE1"]);
		Assert.Equal("*", values["IND1"]);
		Assert.False(values.ContainsKey("IND2"));
	}

	[Fact]
	public void An_address_block_fills_the_field_and_the_lines_DocProd_continues_it_into()
	{
		var values = Resolve("""
		{ "ADDR1": { "kind": "interest", "useCodes": ["1C"], "prop": "addressBlock", "row": 1, "line": 0, "of": 4 },
		  "ADDR2": { "kind": "interest", "useCodes": ["1C"], "prop": "addressBlock", "row": 1, "line": 1, "of": 4 },
		  "ADDR3": { "kind": "interest", "useCodes": ["1C"], "prop": "addressBlock", "row": 1, "line": 2, "of": 4 },
		  "ADDR4": { "kind": "interest", "useCodes": ["1C"], "prop": "addressBlock", "row": 1, "line": 3, "of": 4 },
		  "ADDR2A": { "kind": "interest", "useCodes": ["1C"], "prop": "addressBlock", "row": 2, "line": 0, "of": 2 },
		  "ADDR2B": { "kind": "interest", "useCodes": ["1C"], "prop": "addressBlock", "row": 2, "line": 1, "of": 2 },
		  "ADDR2X": { "kind": "interest", "useCodes": ["1C"], "prop": "addressBlock", "row": 2, "line": 2, "of": 3 },
		  "DESC1A": { "kind": "interest", "useCodes": ["1C"], "prop": "propertyDescriptionLine1", "row": 1 },
		  "PREMNO2": { "kind": "interest", "useCodes": ["1C"], "prop": "riskLocationNumber", "row": 2 } }
		""");
		// Rows follow PMSP1200's key: use code, unit, description sequence (FIRST BANK is sequence 1).
		Assert.Equal("FIRST BANK", values["ADDR1"]);
		Assert.Equal("ATTN LOANS", values["ADDR2"]);
		Assert.Equal("PO BOX 1", values["ADDR3"]);
		Assert.Equal("KENT WA 98031", values["ADDR4"]);
		Assert.Equal("SECOND BANK", values["ADDR2A"]);
		// Two fields, three lines: DocProd's CusSetAddr prints the first two; the city line doesn't print.
		Assert.Equal("PO BOX 2", values["ADDR2B"]);
		Assert.Equal("KENT WA 98031-1234", values["ADDR2X"]);
		Assert.Equal("BUILDING", values["DESC1A"]);
		Assert.Equal("2", values["PREMNO2"]);
	}

	[Fact]
	public void Templates_compose_hidden_variables_and_print_nothing_when_the_first_is_empty()
	{
		var values = Resolve("""
		{ ">XLOC1": { "kind": "coverage", "codes": ["PEAK"], "prop": "riskLocationNumber", "row": 1 },
		  "> DESC1": { "kind": "building", "codes": ["PEAK"], "prop": "description", "row": 1 },
		  ">XLOC2": { "kind": "coverage", "codes": ["PEAK"], "prop": "riskLocationNumber", "row": 9 },
		  "LINE1": { "kind": "template", "text": "<<LOC1>> - <<DESC1>>" },
		  "LINE2": { "kind": "template", "text": "<<LOC2>> - <<DESC1>>" },
		  "PREM1": { "kind": "template", "text": "{LOC1}" } }
		""");
		Assert.Equal("1 - WAREHOUSE", values["LINE1"]);
		Assert.False(values.ContainsKey("LINE2"));
		Assert.Equal("1", values["PREM1"]);
		Assert.DoesNotContain(values.Keys, k => k.StartsWith('>'));
	}

	[Fact]
	public void EZ_capture_and_form_attachments_are_read_by_row()
	{
		var values = Resolve("""
		{ "DESCA1": { "kind": "ez", "formCode": "BP0430", "slot": "EZTXT30V2", "row": 1 },
		  "DESCA2": { "kind": "ez", "formCode": "BP0430", "slot": "EZTXT30V2", "row": 2 },
		  "PREM1": { "kind": "formLocation", "formCode": "CP1211", "prop": "riskLocationNumber", "row": 1 },
		  "BLDG1": { "kind": "formLocation", "formCode": "CP1211", "prop": "riskSubLocationNumber", "row": 1 } }
		""");
		Assert.Equal("OFFICE", values["DESCA1"]);
		Assert.Equal("COOLER", values["DESCA2"]);
		Assert.Equal("4", values["PREM1"]);
		Assert.Equal("2", values["BLDG1"]);
	}

	[Fact]
	public void Binding_prints_the_policy_value_in_each_empty_Documaker_field()
	{
		const string html = "<section class=\"form-page\">" +
			"<span data-legacy-field=\"FROM DATE1\" data-maxlen=\"10\" id=\"a\" class=\"abs field\"></span>" +
			"<span data-legacy-field=\"&gt;XLOC1\" data-maxlen=\"5\" id=\"b\" class=\"abs field\"></span>" +
			"<span data-legacy-field=\"ADDR1\" style=\"left:1px\" class=\"abs field\"></span>" +
			"<span class=\"abs field\" data-legacy-field=\"DAY\" data-entry=\"manual\">{{ entry.DAY }}</span>" +
			"<span data-legacy-field=\"BAD&quot;NAME\" class=\"abs field\"></span></section>";
		var bound = LegacyFieldBinding.Bind(html, new HashSet<string> { "ADDR1" });
		Assert.Contains("id=\"a\" class=\"abs field\">{{ legacy[\"FROM DATE1\"] }}</span>", bound);
		Assert.Contains("data-legacy-field=\"&gt;XLOC1\" data-maxlen=\"5\" id=\"b\" class=\"abs field\"></span>", bound);
		Assert.Contains("style=\"left:1px;white-space:pre-line\" class=\"abs field\">{{ legacy[\"ADDR1\"] }}</span>", bound);
		Assert.Contains(">{{ entry.DAY }}</span>", bound);
		Assert.Contains("data-legacy-field=\"BAD&quot;NAME\" class=\"abs field\"></span>", bound);
	}

	private static Dictionary<string, JsonObject> Rules(string json) =>
		JsonNode.Parse(json)!.AsObject().ToDictionary(r => r.Key, r => r.Value!.AsObject());

	private const string PeakRules = """
		{ "POLNUM": { "kind": "scalar", "value": "policyNumber" },
		  "PREMNO1": { "kind": "coverage", "codes": ["PEAK"], "prop": "riskLocationNumber", "row": 1, "schedule": "OVP1230B" },
		  ">XLOC1": { "kind": "coverage", "codes": ["PEAK"], "prop": "riskLocationNumber", "row": 1, "schedule": "OVP1230B" },
		  "LINE1": { "kind": "template", "text": "PREMISES <<LOC1>>" },
		  "NAME1": { "kind": "interest", "useCodes": ["1C"], "prop": "name", "row": 1 } }
		""";

	[Fact]
	public void Form_overflow_repeats_the_form_for_the_schedule_records()
	{
		var layout = new FormLayout([new FormImage("P1230C", 1)], new FormOverflow(1, 0, null));
		var forms = LegacyFieldResolver.ResolveForm(Policy, Rules(PeakRules), layout);

		Assert.Equal(2, forms.Copies.Count);
		var first = forms.Copies[0]["P1230C"].Single().Values;
		var second = forms.Copies[1]["P1230C"].Single().Values;
		Assert.Equal("1", first["PREMNO1"]);
		Assert.Equal("3", second["PREMNO1"]);
		Assert.Equal("PREMISES 3", second["LINE1"]);
		// Fields outside the schedule repeat on every copy.
		Assert.Equal("CPP 1234567 00", second["POLNUM"]);
		Assert.Equal("FIRST BANK", second["NAME1"]);
		Assert.Equal("CPP 1234567 00", forms.First["POLNUM"]);
	}

	[Fact]
	public void Without_DocProd_overflow_the_form_prints_once_and_extra_records_do_not_print()
	{
		var layout = new FormLayout([new FormImage("P1230B", 1)], null);
		var forms = LegacyFieldResolver.ResolveForm(Policy, Rules(PeakRules), layout);
		Assert.Single(forms.Copies);
		Assert.Equal("1", forms.Copies[0]["P1230B"].Single().Values["PREMNO1"]);
		// A form whose images aren't known is one group of pages.
		Assert.Equal("1", LegacyFieldResolver.ResolveForm(Policy, Rules(PeakRules), FormLayout.None).Copies[0][FormLayout.AllPages][0].Values["PREMNO1"]);
	}

	[Fact]
	public void Image_overflow_puts_the_first_records_on_the_first_image_and_repeats_the_overflow_image_for_the_rest()
	{
		// CP 12 18 10 12's shape: loss payees on page 1 (CP1218A), more on the schedule page (CP1218SCHEDA) only when they don't fit.
		var rules = Rules("""
			{ "POLNUM": { "kind": "scalar", "value": "policyNumber" },
			  "ADDR1A": { "kind": "interest", "useCodes": ["1C"], "prop": "name", "row": 1, "schedule": "OVCP1218A" } }
			""");
		FormLayout Layout(int first, int per) =>
			new([new FormImage("CP1218A", 3), new FormImage("CP1218SCHEDA", 1)], new FormOverflow(per, first, "CP1218SCHEDA"));

		var fits = LegacyFieldResolver.ResolveForm(Policy, rules, Layout(first: 3, per: 5)).Copies.Single();
		Assert.Equal("FIRST BANK", fits["CP1218A"].Single().Values["ADDR1A"]);
		Assert.Empty(fits["CP1218SCHEDA"]);

		var overflows = LegacyFieldResolver.ResolveForm(Policy, rules, Layout(first: 1, per: 1)).Copies.Single();
		Assert.Equal("FIRST BANK", overflows["CP1218A"].Single().Values["ADDR1A"]);
		var schedulePage = Assert.Single(overflows["CP1218SCHEDA"]);
		Assert.Equal("SECOND BANK", schedulePage.Values["ADDR1A"]);
		Assert.Equal("CPP 1234567 00", schedulePage.Values["POLNUM"]);
	}

	[Fact]
	public void On_a_page_holding_one_record_numbered_fields_are_lines_of_that_record()
	{
		var rules = Rules("""
			{ "DESC1": { "kind": "interest", "useCodes": ["1C"], "prop": "name", "row": 1, "schedule": "OVCG2018" },
			  "DESC2": { "kind": "interest", "useCodes": ["1C"], "prop": "optional", "row": 2, "schedule": "OVCG2018" } }
			""");
		var forms = LegacyFieldResolver.ResolveForm(Policy, rules, new FormLayout([new FormImage("G2018C", 1)], new FormOverflow(1, 0, null)));
		Assert.Equal(2, forms.Copies.Count);
		Assert.Equal("FIRST BANK", forms.Copies[0]["G2018C"][0].Values["DESC1"]);
		Assert.Equal("ATTN LOANS", forms.Copies[0]["G2018C"][0].Values["DESC2"]);
		Assert.Equal("SECOND BANK", forms.Copies[1]["G2018C"][0].Values["DESC1"]);
	}

	[Fact]
	public void The_bound_template_repeats_each_image_s_pages_for_its_copies()
	{
		const string html = "<p>x</p>" +
			"<section class=\"form-page\" id=\"p1\"><span data-legacy-field=\"ADDR1A\" class=\"abs field\"></span></section>" +
			"<section class=\"form-page\" id=\"p2\"></section>" +
			"<section class=\"form-page form-page-landscape\" id=\"p3\"><span data-legacy-field=\"ADDR1A\" class=\"abs field\"></span></section>";
		var layout = new FormLayout([new FormImage("CP1218A", 2), new FormImage("CP1218SCHEDA", 1)], null);
		var bound = LegacyFieldBinding.Bind(html, layout: layout);
		Assert.StartsWith("<p>x</p>{% for form in legacy_forms %}{% for legacy in form[\"CP1218A\"] %}<section class=\"form-page\" id=\"p1\">", bound);
		Assert.Contains("id=\"p2\"></section>{% endfor %}{% for legacy in form[\"CP1218SCHEDA\"] %}<section class=\"form-page form-page-landscape\" id=\"p3\">", bound);
		Assert.EndsWith("</section>{% endfor %}{% endfor %}", bound);
		// Pages that don't add up to the images: every page is the first image.
		var mismatch = LegacyFieldBinding.Bind(html, layout: new FormLayout([new FormImage("CP1218A", 1)], null));
		Assert.Single(System.Text.RegularExpressions.Regex.Matches(mismatch, "\\{% for legacy"));
		Assert.Contains("{% for legacy in form[\"*\"] %}", LegacyFieldBinding.Bind(html, layout: FormLayout.None));
		Assert.DoesNotContain("legacy_forms", LegacyFieldBinding.Bind(html));
	}

	[Fact]
	public void The_generated_rules_carry_each_form_s_images_and_DocProd_overflow()
	{
		var rules = new LegacyFieldRules(Path.Combine(GoldenCases.RepoRoot, "FaCT.DocDesigner.POC", "Legacy", "wip-field-rules.json"));
		// SETRCPTB image entry 1;5;3: three on the first image, five on each schedule page.
		var cp1218 = rules.Layout("CP1218-1012");
		Assert.Equal(["CP1218A", "CP1218SCHEDA"], cp1218.ImageNames);
		Assert.Equal([3, 1], cp1218.Images.Select(i => i.Pages));
		Assert.Equal(new FormOverflow(5, 3, "CP1218SCHEDA"), cp1218.Overflow);
		// Form entries: CP 12 30 A repeats per 22 premises, CG 20 18 per additional insured; CP 12 30 06 95 never overflows.
		Assert.Equal(new FormOverflow(22, 0, null), rules.Layout("CP1230A-0695").Overflow);
		Assert.Equal(new FormOverflow(1, 0, null), rules.Layout("CG2018-0413").Overflow);
		Assert.Null(rules.Layout("CP1230-0695").Overflow);
		Assert.Equal("OVP1230B", rules.For("CP1230A-0695")!["LIMIT1"]["schedule"]!.GetValue<string>());
		Assert.False(rules.For("CP1230-0695")!.ContainsKey("$form"));
		Assert.Same(FormLayout.None, rules.Layout("NOT-A-FORM"));
	}

	[Theory]
	[InlineData("QAP233573100", true)]
	[InlineData("CPP0003480", false)]
	[InlineData("../secrets", false)]
	[InlineData("cpp000348000", false)]
	public void Policy_numbers_are_symbol_number_and_module(string number, bool valid) =>
		Assert.Equal(valid, PolicyStore.IsValidNumber(number));

	[Fact]
	public void The_generated_rules_cover_the_converted_WIP_forms()
	{
		var path = Path.Combine(GoldenCases.RepoRoot, "FaCT.DocDesigner.POC", "Legacy", "wip-field-rules.json");
		var rules = new LegacyFieldRules(path);
		var cp1230 = rules.For("CP1230-0695");
		Assert.NotNull(cp1230);
		Assert.Equal("coverage", cp1230!["LIMIT1"]["kind"]!.GetValue<string>());
		Assert.Equal("PEAK", cp1230["LIMIT1"]["codes"]![0]!.GetValue<string>());
		Assert.Equal("policyNumber", cp1230["POLNUM"]["value"]!.GetValue<string>());
		Assert.Null(rules.For("NOT-A-FORM"));
	}
}

/// <summary>The fill-in page and print with ?policy=: the form's policy fields show what DocProd would print.</summary>
public sealed class LegacyPolicyEndpointTests(ClauseAppFactory factory) : IClassFixture<ClauseAppFactory>
{
	private readonly HttpClient _client = factory.CreateClient();

	// A converted CP 12 30 06 95 cut down to a few of its fields (the rules are the generated ones for that edition).
	private const string Form = "<section class=\"form-page\">" +
		"<span data-legacy-field=\"POLNUM\" data-maxlen=\"15\" class=\"abs field\" style=\"left:100px;top:60px;width:200px;height:16px\"></span>" +
		"<span data-legacy-field=\"PREMNO1\" data-maxlen=\"5\" class=\"abs field\" style=\"left:100px;top:120px;width:60px;height:16px\"></span>" +
		"<span data-legacy-field=\"LIMIT1\" data-maxlen=\"12\" class=\"abs field\" style=\"left:200px;top:120px;width:120px;height:16px\"></span>" +
		"<span data-legacy-field=\"FROM DATE1\" data-maxlen=\"10\" class=\"abs field\" style=\"left:360px;top:120px;width:120px;height:16px\"></span>" +
		"<span data-legacy-field=\"&gt;XLOC1\" data-maxlen=\"5\" class=\"abs field\" style=\"left:500px;top:120px;width:60px;height:16px\"></span>" +
		"</section>";

	private async Task SaveAsync()
	{
		(await _client.PutAsJsonAsync("/api/templates/CP1230-0695/draft", new { project = new { }, html = Form, css = "" })).EnsureSuccessStatusCode();
		Directory.CreateDirectory(factory.Folder.PoliciesRoot);
		var policy = JsonNode.Parse(LegacyPolicyDataTests.PolicyJson)!.AsObject();
		await File.WriteAllTextAsync(Path.Combine(factory.Folder.PoliciesRoot, "CPP123456700.json"), policy.ToJsonString());
		// A policy whose values look like markup and Liquid: they must print as text.
		policy["number"] = "CPP765432100";
		policy["lines"]![0]!["coverages"]![1]!["fromDate"] = "{{ 7 | times: 6 }}";
		policy["lines"]![0]!["coverages"]![1]!["riskLocationNumber"] = "<b>1</b>";
		await File.WriteAllTextAsync(Path.Combine(factory.Folder.PoliciesRoot, "CPP765432100.json"), policy.ToJsonString());
	}

	[Fact]
	public async Task The_fill_in_page_prints_the_policy_values_and_offers_the_loaded_policies()
	{
		await SaveAsync();
		var page = await _client.GetStringAsync("/api/templates/CP1230-0695/fill.html?policy=CPP123456700");
		Assert.Contains(">CPP 1234567 00</span>", page);
		Assert.Contains(">1</span>", page);
		Assert.Contains(">$125,001</span>", page);
		Assert.Contains(">12/01/2026</span>", page);
		Assert.Contains("<form id=\"wip-policy\" method=\"get\" action=\"/api/templates/CP1230-0695/fill.html\">", page);
		Assert.Contains("<option value=\"CPP123456700\" selected>CPP123456700</option>", page);
		Assert.Contains("fill.pdf?version=", page);
		Assert.Contains("&amp;policy=CPP123456700", page);
	}

	[Fact]
	public async Task Without_a_policy_the_policy_fields_stay_empty()
	{
		await SaveAsync();
		var page = await _client.GetStringAsync("/api/templates/CP1230-0695/fill.html");
		Assert.DoesNotContain("CPP 1234567 00", page);
		Assert.Contains("<option value=\"\">(example data)</option>", page);
	}

	[Fact]
	public async Task The_print_has_the_policy_values()
	{
		await SaveAsync();
		using var response = await _client.PostAsync("/api/templates/CP1230-0695/fill.pdf?policy=CPP123456700",
			new FormUrlEncodedContent(new Dictionary<string, string>()));
		Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
		using var pdf = PdfDocument.Open(await response.Content.ReadAsByteArrayAsync());
		var text = string.Join(" ", pdf.GetPage(1).GetWords().Select(w => w.Text));
		Assert.Contains("1234567", text);
		Assert.Contains("$125,001", text);
		Assert.Contains("12/01/2026", text);
	}

	[Fact]
	public async Task Policy_values_cannot_inject_markup_or_Liquid()
	{
		await SaveAsync();
		var values = await _client.GetFromJsonAsync<JsonElement>("/api/templates/CP1230-0695/policy-values?policy=CPP765432100");
		Assert.Equal("<b>1</b>", values.GetProperty("values").GetProperty("PREMNO1").GetString());
		var page = await _client.GetStringAsync("/api/templates/CP1230-0695/fill.html?policy=CPP765432100");
		Assert.DoesNotContain("<b>1</b>", page);
		Assert.Contains("&lt;b&gt;1&lt;/b&gt;", page);
		Assert.DoesNotContain(">42<", page);
	}

	[Theory]
	[InlineData("../x", HttpStatusCode.BadRequest)]
	[InlineData("CPP999999900", HttpStatusCode.NotFound)]
	public async Task Unknown_or_invalid_policies_are_refused(string policy, HttpStatusCode expected)
	{
		await SaveAsync();
		using var response = await _client.GetAsync($"/api/templates/CP1230-0695/fill.html?policy={Uri.EscapeDataString(policy)}");
		Assert.Equal(expected, response.StatusCode);
	}

	[Fact]
	public async Task More_premises_than_the_schedule_holds_print_on_a_second_copy_of_the_form()
	{
		await SaveAsync();
		(await _client.PutAsJsonAsync("/api/templates/CP1230A-0695/draft", new { project = new { }, html = Form, css = "" })).EnsureSuccessStatusCode();
		// 23 peak-season premises. CP 12 30 A holds 22 a copy (DocProd SETRCPTB 1;22;0), so it prints twice; the older
		// CP 12 30 06 95 has no overflow entry, so DocProd prints it once and premises 23 doesn't print.
		var policy = JsonNode.Parse(LegacyPolicyDataTests.PolicyJson)!.AsObject();
		policy["number"] = "CPP555555500";
		var coverages = new JsonArray();
		for (var premises = 1; premises <= 23; premises++)
		{
			coverages.Add(new JsonObject
			{
				["$type"] = "CommercialFirePEAKCoverage", ["code"] = "PEAK", ["insuranceLineCode"] = "CF", ["riskLocationNumber"] = premises,
				["riskSubLocationNumber"] = 1, ["limit"] = premises * 1000, ["fromDate"] = "2026-11-01", ["toDate"] = "2027-01-15",
			});
		}
		policy["lines"]![0]!["coverages"] = coverages;
		await File.WriteAllTextAsync(Path.Combine(factory.Folder.PoliciesRoot, "CPP555555500.json"), policy.ToJsonString());

		var result = await _client.GetFromJsonAsync<JsonElement>("/api/templates/CP1230A-0695/policy-values?policy=CPP555555500");
		var copies = result.GetProperty("forms").EnumerateArray().Select(f => f.GetProperty("P1230C")[0]).ToList();
		Assert.Equal(2, copies.Count);
		Assert.Equal("22", copies[0].GetProperty("PREMNO22").GetString());
		Assert.Equal("23", copies[1].GetProperty("PREMNO1").GetString());
		Assert.False(copies[1].TryGetProperty("PREMNO2", out _));

		async Task<List<string>> PagesAsync(string form)
		{
			using var response = await _client.PostAsync($"/api/templates/{form}/fill.pdf?policy=CPP555555500",
				new FormUrlEncodedContent(new Dictionary<string, string>()));
			Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
			using var pdf = PdfDocument.Open(await response.Content.ReadAsByteArrayAsync());
			return pdf.GetPages().Select(p => string.Join(" ", p.GetWords().Select(w => w.Text))).ToList();
		}

		var overflowing = await PagesAsync("CP1230A-0695");
		Assert.Equal(2, overflowing.Count);
		Assert.Contains("23000", overflowing[1]);
		Assert.Contains("5555555", overflowing[1]);
		var once = await PagesAsync("CP1230-0695");
		Assert.Single(once);
		Assert.Contains("$1,000", once[0]);
	}

	[Fact]
	public async Task The_values_endpoint_lists_what_each_field_prints()
	{
		await SaveAsync();
		var result = await _client.GetFromJsonAsync<JsonElement>("/api/templates/CP1230-0695/policy-values?policy=CPP123456700");
		var values = result.GetProperty("values");
		Assert.Equal("CPP 1234567 00", values.GetProperty("POLNUM").GetString());
		Assert.Equal("3", values.GetProperty("PREMNO2").GetString());
		Assert.Contains("CPP123456700", (await _client.GetFromJsonAsync<string[]>("/api/policies"))!);
	}
}
