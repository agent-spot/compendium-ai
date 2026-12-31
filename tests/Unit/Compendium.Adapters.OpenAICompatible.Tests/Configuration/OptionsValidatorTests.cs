// -----------------------------------------------------------------------
// <copyright file="OptionsValidatorTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.OpenAICompatible.Tests.Configuration;

/// <summary>
/// The options that could not work, or that would take the key elsewhere, stop the start.
/// </summary>
public class OptionsValidatorTests
{
    public static TheoryData<string, Action<OpenAICompatibleOptions>> Refused => new()
    {
        { "no address", o => o.BaseUrl = string.Empty },
        { "a relative address", o => o.BaseUrl = "/v1" },
        { "another scheme", o => o.BaseUrl = "file:///etc" },
        { "a route to another host", o => o.Routes.Models = "https://other.example.com/models" },
        { "a route to another host, without a scheme", o => o.Routes.Models = "//other.example.com/models" },
        { "a route above the address", o => o.Routes.Models = "../models" },
        { "no time", o => o.TimeoutSeconds = 0 },
        { "an unknown dialect", o => o.Dialect = "other" },
        { "an unknown effort", o => o.ReasoningEfforts["Huge"] = "huge" },
        { "constants that are no object", o => o.BodyJson = "[]" },
        { "constants that are no JSON", o => o.BodyJson = "{" },
        { "constants that change the model", o => o.BodyJson = """{"model":"other"}""" },
        { "an unknown error", o => o.Errors["403"] = "Whatever" },
        { "a status that is no error", o => o.Errors["200"] = "InvalidRequest" },
        { "a filter in a path", o => o.ModelList.Id = "ids[?(@.a)]" },
        { "a path too deep", o => o.ModelList.Id = "a.b.c.d.e.f.g.h.i" },
        { "an array in the usage", o => o.Usage.CacheRead = "usage[].cached" },
        { "an unknown date", o => o.ModelList.RetiresOn = new DateRule { Path = "end", Format = "yyyy" } },
        { "a price without a currency", o => o.ModelList.Prices.Input.Path = "price" },
        {
            "an unknown unit", o =>
            {
                o.ModelList.Prices.Currency = "USD";
                o.ModelList.Prices.Input = new PriceLine { Path = "price", Unit = "page" };
            }
        },
        { "a condition without a list", o => o.ModelList.Prices.Input.Where.Add(new FieldCondition { Path = "a", EqualTo = "b" }) },
        { "a condition on nothing", o => o.ModelList.ServedWhen.Add(new FieldCondition { EqualTo = "true" }) },
    };

    private static ValidateOptionsResult Validate(Action<OpenAICompatibleOptions>? configure)
    {
        var options = new OpenAICompatibleOptions { BaseUrl = RecordedProvider.BaseUrl };
        configure?.Invoke(options);
        return new OpenAICompatibleOptionsValidator().Validate(null, options);
    }

    [Fact]
    public void AnAddress_IsEnough() => Validate(null).Succeeded.Should().BeTrue();

    [Theory]
    [MemberData(nameof(Refused))]
    public void WhatCouldNotWork_IsRefused(string what, Action<OpenAICompatibleOptions> configure) =>
        Validate(configure).Failed.Should().BeTrue(what);
}
