using System.Text.Json;
using FaCT.DocDesigner.POC.Rendering;
using FaCT.DocDesigner.POC.Templates;
using FaCT.DocDesigner.POC.Tests.Clauses;
using Microsoft.Extensions.DependencyInjection;

namespace FaCT.DocDesigner.POC.Tests.Forms;

/// <summary>premium and lookup: forms filled from the Orbital policy document (models/orbital-policy). DocGen has the same tests.</summary>
public sealed class PolicyFilterTests(ClauseAppFactory factory) : IClassFixture<ClauseAppFactory>
{
	private const string Policy = """
		{
		  "quote": { "commercialAuto": { "vehicles": [ { "vehicleId": "V1" }, { "vehicleId": "V2" } ] } },
		  "vehicleDetails": [ { "vehicleId": "V1", "ageGroup": "5", "rating": { "sizeClass": "PPT/ALL OTHER" } }, { "vehicleId": "V2", "ageGroup": "3" } ],
		  "rating": { "premiumSummary": { "lines": [
		    { "line": "CA", "premium": 3317.5, "coverages": [ { "code": "HIRE", "premium": 25 }, { "code": "NONOWN", "premium": 125 } ],
		      "units": [
		        { "vehicleId": "V1", "premium": 2001.5, "coverages": [ { "code": "LIAB", "premium": 1267 }, { "code": "UN", "premium": 182 }, { "code": "UNPD", "premium": 0 }, { "code": "COLL", "premium": 552.5 } ] },
		        { "vehicleId": "V2", "premium": 900, "coverages": [ { "code": "LIAB", "premium": 900 } ] } ] },
		    { "line": "FA", "units": [ { "vehicleId": "V1", "premium": 2001.5, "coverages": [ { "code": "LIAB", "premium": 1 } ] } ] } ] } }
		}
		""";

	private DocumentComposer Composer => factory.Services.GetRequiredService<DocumentComposer>();

	private async Task<string> RenderAsync(string liquid)
	{
		var result = await Composer.ComposeAsync("<p>[" + liquid + "]</p>", "", JsonDocument.Parse(Policy).RootElement);
		Assert.True(result.Error is null, result.Error);
		var page = result.Html!;
		return page[(page.IndexOf("<p>[", StringComparison.Ordinal) + 4)..page.IndexOf("]</p>", StringComparison.Ordinal)];
	}

	[Theory]
	[InlineData("'CA', 'V1', 'LIAB'", "1267")]
	[InlineData("'CA', 'V1', 'UN,UNPD'", "182")]
	[InlineData("'CA', 'V1', 'LIAB, COLL'", "1819.5")]
	[InlineData("'CA', 'V2', 'LIAB'", "900")]
	[InlineData("'FA', 'V1', 'LIAB'", "1")]
	[InlineData("'CA', '', 'LIAB,HIRE,NONOWN'", "150")]
	[InlineData("'CA', '*', 'LIAB,HIRE,NONOWN'", "2317")]
    [InlineData("'CA', 'V1', '*'", "2001.5")]
    [InlineData("'CA', '', '*'", "3317.5")]
    [InlineData("'CA', '*', '*'", "3317.5")]
	public async Task Premium_totals_the_codes_of_a_unit_the_line_or_everything(string arguments, string expected) =>
		Assert.Equal(expected, await RenderAsync("{{ rating.premiumSummary | premium: " + arguments + " }}"));

	[Fact]
	public async Task Premium_is_nothing_when_no_coverage_is_written_but_zero_when_it_is_written_at_no_charge()
	{
		Assert.Equal("", await RenderAsync("{{ rating.premiumSummary | premium: 'CA', 'V1', 'COMP' }}"));
		Assert.Equal("None", await RenderAsync("{{ rating.premiumSummary | premium: 'CA', 'V9', 'LIAB' | default: 'None' }}"));
		Assert.Equal("0", await RenderAsync("{{ rating.premiumSummary | premium: 'CA', 'V1', 'UNPD' }}"));
		Assert.Equal("", await RenderAsync("{{ missing | premium: 'CA', 'V1', 'LIAB' }}"));
	}

	[Fact]
	public async Task Premium_takes_the_unit_from_the_loop()
	{
		var text = await RenderAsync(
			"{% for vehicle in quote.commercialAuto.vehicles %}{{ rating.premiumSummary | premium: 'CA', vehicle.vehicleId, 'LIAB' | dollars }};{% endfor %}");
		Assert.Equal("$1,267;$900;", text);
	}

	[Fact]
	public async Task Lookup_finds_a_property_of_the_matching_item()
	{
		Assert.Equal("5", await RenderAsync("{{ vehicleDetails | lookup: 'vehicleId', 'V1', 'ageGroup' }}"));
		Assert.Equal("PPT/ALL OTHER", await RenderAsync("{{ vehicleDetails | lookup: 'vehicleId', 'V1', 'rating.sizeClass' }}"));
		Assert.Equal("", await RenderAsync("{{ vehicleDetails | lookup: 'vehicleId', 'V2', 'rating.sizeClass' }}"));
		Assert.Equal("", await RenderAsync("{{ vehicleDetails | lookup: 'vehicleId', 'V9', 'ageGroup' }}"));
		Assert.Equal("", await RenderAsync("{{ vehicleDetails | lookup: 'vehicleId', nothing, 'ageGroup' }}"));
		Assert.Equal("3;5;", await RenderAsync(
			"{% for vehicle in quote.commercialAuto.vehicles reversed %}{{ vehicleDetails | lookup: 'vehicleId', vehicle.vehicleId, 'ageGroup' }};{% endfor %}"));
	}

	[Fact]
	public async Task Calculated_fields_compile_to_the_filters()
	{
		var premium = ExpressionCompiler.Compile("premium(rating.premiumSummary, 'CA', 'V1', 'UN,UNPD') + premium(rating.premiumSummary, 'CA', '', 'HIRE')");
		Assert.Equal("207", await RenderAsync(premium.Liquid + "{{ " + premium.Result + " }}"));
		var lookup = ExpressionCompiler.Compile("concat('Age ', lookup(vehicleDetails, 'vehicleId', 'V1', 'ageGroup'))");
		Assert.Equal("Age 5", await RenderAsync(lookup.Liquid + "{{ " + lookup.Result + " }}"));
	}
}
