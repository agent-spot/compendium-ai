// -----------------------------------------------------------------------
// <copyright file="ModelListTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.OpenAICompatible.Tests.Http;

/// <summary>
/// The list of the models, read where the options say: what is not said is unknown, what could be read in two ways is
/// refused.
/// </summary>
public class ModelListTests
{
    private static Task<Result<IReadOnlyList<AIModel>>> List(string answer, Action<ModelListOptions>? configure = null) =>
        new RecordedProvider().Answers(answer).Provider(o => configure?.Invoke(o.ModelList)).ListModelsAsync();

    [Fact]
    public async Task WithoutPaths_AModelIsItsId_AndTheRestIsUnknown()
    {
        var model = (await List("""{"data":[{"id":"m-1","owned_by":"maker"},{"id":"m-2"}]}""")).Value;

        model.Select(m => (m.Id, m.Name, m.Provider)).Should().Equal(("m-1", "m-1", "maker"), ("m-2", "m-2", "recorded"));
        model[0].ContextWindow.Should().BeNull();
        model[0].PricingInputPerMillion.Should().BeNull();
        model[0].PricingCurrency.Should().BeNull();
        model[0].PricingTiers.Should().BeNull();
        model[0].Classes.Should().BeNull();
        model[0].Parameters.Should().BeNull();
        model[0].RetiresOn.Should().BeNull();
    }

    [Fact]
    public async Task EveryField_IsReadAtItsPath()
    {
        var models = await List(
            """
            {"models":[{"key":"m-1","title":"Model 1","kind":"chat","limits":{"context":200000,"output":"8000"},"in":["text","image"],
              "tools":true,"params":["temperature","max_tokens"],"end":"31/01/2027",
              "price":{"in":"0.000002","out":"0.00001","read":"0.0000002","write":"0.0000025","in_long":"0.000004","out_long":"0.00002","read_long":"0.0000004","write_long":"0.000005"}}]}
            """,
            l =>
            {
                l.Items = "models[]";
                l.Id = "key";
                l.Name = "title";
                l.Class.Path = "kind";
                l.Class.Values["chat"] = "conversation";
                l.ContextWindow.Path = "limits.context";
                l.MaxOutput.Path = "limits.output";
                l.InputModalities.Path = "in";
                l.Tools.Path = "tools";
                l.Accepted.Path = "params";
                l.AcceptedComplete = true;
                l.RetiresOn = new DateRule { Path = "end", Format = "dd/MM/yyyy" };
                l.Prices = new PriceOptions
                {
                    Currency = "USD",
                    Input = new PriceLine { Path = "price.in", Unit = "token" },
                    Output = new PriceLine { Path = "price.out", Unit = "token" },
                    CacheRead = new PriceLine { Path = "price.read", Unit = "token" },
                    CacheWrite = new PriceLine { Path = "price.write", Unit = "token" },
                    Above = new PriceTierOptions
                    {
                        InputTokens = 128_000,
                        Input = new PriceLine { Path = "price.in_long", Unit = "token" },
                        Output = new PriceLine { Path = "price.out_long", Unit = "token" },
                        CacheRead = new PriceLine { Path = "price.read_long", Unit = "token" },
                        CacheWrite = new PriceLine { Path = "price.write_long", Unit = "token" },
                    },
                };
            });

        var model = models.Value.Single();
        model.Id.Should().Be("m-1");
        model.Name.Should().Be("Model 1");
        model.Classes.Should().Equal("conversation");
        model.ContextWindow.Should().Be(200_000);
        model.MaxOutputTokens.Should().Be(8_000);
        model.SupportsVision.Should().BeTrue();
        model.InputModalities.Should().Be(Modalities.Text);
        model.SupportsTools.Should().BeTrue();
        model.Parameters!.Accepts("top_p").Should().BeFalse();
        model.RetiresOn.Should().Be(new DateOnly(2027, 1, 31));
        model.PricingInputPerMillion.Should().Be(2m);
        model.PricingOutputPerMillion.Should().Be(10m);
        model.PricingCacheReadPerMillion.Should().Be(0.2m);
        model.PricingCacheWritePerMillion.Should().Be(2.5m);
        model.PricingCurrency.Should().Be("USD");
        model.PricingTiers.Should().Equal(new ModelPriceTier
        {
            AboveInputTokens = 128_000,
            InputPerMillion = 4m,
            OutputPerMillion = 20m,
            CacheReadPerMillion = 0.4m,
            CacheWritePerMillion = 5m,
        });
    }

    [Theory]
    [InlineData("1790000000", "unix", 2026, 9, 21)]
    [InlineData("\"2027-02-01\"", "yyyy-MM-dd", 2027, 2, 1)]
    [InlineData("\"02/01/2027\"", "MM/dd/yyyy", 2027, 2, 1)]
    public async Task ADate_IsReadInItsFormat(string date, string format, int year, int month, int day)
    {
        var models = await List(
            $$"""{"data":[{"id":"m-1","end":{{date}}}]}""", l => l.RetiresOn = new DateRule { Path = "end", Format = format });

        models.Value.Single().RetiresOn.Should().Be(new DateOnly(year, month, day));
    }

    [Fact]
    public async Task WhatIsNotUnderstood_IsUnknown_NeverZeroNorAFailure()
    {
        var models = await List(
            """{"data":[{"id":"m-1","kind":"new","context":0,"end":"soon","price":"0"}]}""",
            l =>
            {
                l.Class.Path = "kind";
                l.Class.Values["chat"] = "conversation";
                l.ContextWindow.Path = "context";
                l.RetiresOn.Path = "end";
                l.Prices.Currency = "USD";
                l.Prices.Input.Path = "price";
            });

        var model = models.Value.Single();
        model.Classes.Should().BeNull();
        model.ContextWindow.Should().BeNull();
        model.RetiresOn.Should().BeNull();
        model.PricingInputPerMillion.Should().BeNull();
    }

    [Fact]
    public async Task AZero_IsAPrice_WhenTheProviderMeansIt()
    {
        var models = await List("""{"data":[{"id":"m-1","price":0}]}""", l =>
        {
            l.Prices.Currency = "EUR";
            l.Prices.ZeroIsUnknown = false;
            l.Prices.Input.Path = "price";
        });

        models.Value.Single().PricingInputPerMillion.Should().Be(0m);
    }

    private static void Priced(ModelListOptions list) => list.Prices = new PriceOptions
    {
        Currency = "USD",
        List = "prices[]",
        Input = new PriceLine
        {
            Path = "amount",
            Unit = "1K tokens",
            Where = [new FieldCondition { Path = "kind", EqualTo = "input" }, new FieldCondition { Path = "batch", EqualTo = "false" }],
        },
    };

    [Fact]
    public async Task APriceInAList_IsTheOneThatMeetsEveryCondition()
    {
        var models = await List(
            """{"data":[{"id":"m-1","prices":[{"kind":"output","batch":false,"amount":9},{"kind":"input","batch":true,"amount":1},{"kind":"input","batch":false,"amount":0.002}]},{"id":"m-2","prices":[]}]}""",
            Priced);

        models.Value.Select(m => m.PricingInputPerMillion).Should().Equal(2m, null);
    }

    [Fact]
    public async Task APriceFoundTwice_IsRefused_NotGuessed()
    {
        var models = await List(
            """{"data":[{"id":"m-1","prices":[{"kind":"input","batch":false,"amount":1},{"kind":"input","batch":false,"amount":2}]}]}""",
            Priced);

        models.Error.Code.Should().Be("AI.ProviderError");
        models.Error.Message.Should().Contain("m-1");
    }

    [Fact]
    public async Task AModel_IsListed_OnlyWhenItMeetsEveryConditionOfService()
    {
        var models = await List(
            """{"data":[{"id":"m-1","live":true,"tier":"a"},{"id":"m-2","live":true,"tier":"b"},{"id":"m-3","live":false,"tier":"a"},{"id":"m-4"}]}""",
            l => l.ServedWhen = [new FieldCondition { Path = "live", EqualTo = "true" }, new FieldCondition { Path = "tier", EqualTo = "a" }]);

        models.Value.Select(m => m.Id).Should().Equal("m-1");
    }

    [Theory]
    [InlineData("""{"data":[{"id":"m-1"},{"id":"m-2"},{"id":"m-3"}]}""")]
    [InlineData("""{"other":[]}""")]
    [InlineData("""{"data":{"id":"m-1"}}""")]
    [InlineData("not json")]
    public async Task ATooLongOrMissingList_IsAFailure_NotAnEmptyList(string answer)
    {
        (await List(answer, l => l.MaxItems = 2)).Error.Code.Should().Be("AI.ProviderError");
    }

    [Fact]
    public async Task AnAnswerOfOneModel_IsRead_AndMissedWhenItIsNotThere()
    {
        (await List("""{"model":{"id":"m-1"}}""", l => l.Items = "model")).Value.Should().ContainSingle();
        (await List("""{"other":{"id":"m-1"}}""", l => l.Items = "model")).Error.Code.Should().Be("AI.ProviderError");
    }

    [Fact]
    public async Task AnAnswerLongerThanTheLimit_IsRefused()
    {
        (await List($$"""{"data":[{"id":"{{new string('m', 200)}}"}]}""", l => l.MaxBytes = 100)).Error.Message.Should().Contain("100");
    }

    [Fact]
    public async Task ARootThatIsTheList_IsRead()
    {
        (await List("""[{"id":"m-1"}]""", l => l.Items = "[]")).Value.Should().ContainSingle();
    }
}
