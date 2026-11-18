using Fluid;
using Fluid.Values;

namespace FaCT.DocDesigner.POC.Rendering;

/// <summary>
/// Filters for forms filled from the Orbital policy document (models/orbital-policy). The same filters, with the same code, are in
/// fact-docgen (CustomDocuments/Html/PolicyFilters.cs) so a template renders the same in both; change them together. Calculated fields
/// reach them through the premium() and lookup() functions (ExpressionCompiler).
/// </summary>
public static class PolicyFilters
{
	public static void Register(FilterCollection filters)
	{
		filters.AddFilter("premium", Premium);
		filters.AddFilter("lookup", Lookup);
	}

	/// <summary>
	/// <c>{{ rating.premiumSummary | premium: "CA", vehicle.vehicleId, "UM,UN,UMPD,UNPD" }}</c>: the total premium of those coverage codes
	/// in one line of the rating premium summary. The unit is a vehicleId, locationId or buildingId (that unit's coverages), "" (the
	/// line's own coverages) or "*" (every unit's and the line's). The codes "*" are the rated total instead: the unit's premium, or the
	/// line's for "" and "*". Nothing when no such coverage or unit is written, so "if empty" still works.
	/// </summary>
	public static async ValueTask<FluidValue> Premium(FluidValue input, FilterArguments arguments, TemplateContext context)
	{
		var line = arguments.At(0).ToStringValue();
		var unit = arguments.At(1).IsNil() ? string.Empty : arguments.At(1).ToStringValue();
		var codes = arguments.At(2).ToStringValue().Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
			.ToHashSet(StringComparer.Ordinal);
		var rated = codes.Count == 1 && codes.Contains("*");
		var total = 0m;
		var found = false;

		void Add(FluidValue premium)
		{
			found = true;
			if (!premium.IsNil()) total += premium.ToNumberValue();
		}

		async Task AddAsync(FluidValue scope)
		{
			if (rated)
			{
				Add(await scope.GetValueAsync("premium", context));
				return;
			}
			foreach (var coverage in (await scope.GetValueAsync("coverages", context)).Enumerate(context))
			{
				if (codes.Contains((await coverage.GetValueAsync("code", context)).ToStringValue())) Add(await coverage.GetValueAsync("premium", context));
			}
		}

		foreach (var item in (await input.GetValueAsync("lines", context)).Enumerate(context))
		{
			if ((await item.GetValueAsync("line", context)).ToStringValue() != line) continue;
			if (unit.Length == 0 || unit == "*") await AddAsync(item);
			if (unit.Length == 0 || (unit == "*" && rated)) continue;
			foreach (var u in (await item.GetValueAsync("units", context)).Enumerate(context))
			{
				if (unit == "*" || await IsUnitAsync(u, unit, context)) await AddAsync(u);
			}
		}
		return found ? NumberValue.Create(total) : NilValue.Instance;
	}

	private static async ValueTask<bool> IsUnitAsync(FluidValue unit, string id, TemplateContext context)
	{
		foreach (var key in new[] { "vehicleId", "locationId", "buildingId" })
		{
			var value = await unit.GetValueAsync(key, context);
			if (!value.IsNil() && value.ToStringValue() == id) return true;
		}
		return false;
	}

	/// <summary>
	/// <c>{{ vehicleDetails | lookup: "vehicleId", vehicle.vehicleId, "ageGroup" }}</c>: a property (a dotted path) of the first item of a
	/// list whose key equals the value, or the item itself without a property. Nothing when no item matches.
	/// </summary>
	public static async ValueTask<FluidValue> Lookup(FluidValue input, FilterArguments arguments, TemplateContext context)
	{
		var key = arguments.At(0).ToStringValue();
		var wanted = arguments.At(1);
		if (wanted.IsNil()) return NilValue.Instance;
		var property = arguments.Count > 2 ? arguments.At(2).ToStringValue() : string.Empty;
		foreach (var item in input.Enumerate(context))
		{
			var value = await item.GetValueAsync(key, context);
			if (value.IsNil() || value.ToStringValue() != wanted.ToStringValue()) continue;
			var result = item;
			foreach (var segment in property.Split('.', StringSplitOptions.RemoveEmptyEntries))
			{
				result = await result.GetValueAsync(segment, context);
			}
			return result;
		}
		return NilValue.Instance;
	}
}
