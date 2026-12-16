#nullable enable
using System.Collections.Generic;
using System.Threading.Tasks;
using CoreRPC.Typescript;
using Xunit;

namespace Tests
{
    public class TypescriptNullabilityTests
    {
        public class Base<T>
        {
            public T Inherited { get; set; } = default!;
        }

        public class Generic<T>
        {
            public T Plain { get; set; } = default!;
            public T? Maybe { get; set; }
            public List<T?> MaybeList { get; set; } = new List<T?>();
        }

        public class Dto : Base<string?>
        {
            public string Required { get; set; } = "";
            public string? Optional { get; set; }
            public Dto? Self { get; set; }
            public int? Number { get; set; }
            public int?[] Numbers { get; set; } = new int?[0];
            public string?[] Array { get; set; } = new string?[0];
            public List<string?>? List { get; set; }
            public List<string> RequiredList { get; set; } = new List<string>();
            public Dictionary<string, string?> Map { get; set; } = new Dictionary<string, string?>();
            public Dictionary<string, List<string?>?> Nested { get; set; } = new Dictionary<string, List<string?>?>();
            public Generic<string?> GenericOfNullable { get; set; } = new Generic<string?>();
            public Generic<string> GenericOfRequired { get; set; } = new Generic<string>();
            public string? WriteOnly { set { } }
        }

#nullable disable
        public class ObliviousDto
        {
            public string ObliviousText { get; set; }
            public List<string> ObliviousList { get; set; }
            public int?[] ObliviousNumbers { get; set; }
        }
#nullable enable

        public class Rpc
        {
            public string? Sync(string required, string? optional) => optional;
            public Task<string?> Async(List<string?> list) => Task.FromResult<string?>(null);
            public Task<Dto> Required(Dto? dto) => Task.FromResult(new Dto());
            public Task Nothing() => Task.CompletedTask;
            public ObliviousDto Oblivious() => new ObliviousDto();
        }

        static string Generate(bool? useNrt = null)
        {
            var opts = new TypescriptGenerationOptions();
            if (useNrt.HasValue)
                opts.UseNullableReferenceTypes = useNrt.Value;
            return TypescriptClientGenerator.GenerateGlueCode(opts, new[] {typeof(Rpc)});
        }

        [Theory]
        [InlineData("Inherited : string | null;")]
        [InlineData("Plain : T;")]
        [InlineData("Maybe : T | null;")]
        [InlineData("MaybeList : (T | null)[];")]
        [InlineData("Required : string;")]
        [InlineData("Optional : string | null;")]
        [InlineData("Self : Dto | null;")]
        [InlineData("Number : number | null;")]
        [InlineData("Numbers : (number | null)[];")]
        [InlineData("Array : (string | null)[];")]
        [InlineData(" List : (string | null)[] | null;")]
        [InlineData("RequiredList : string[];")]
        [InlineData("Map : {[key: string] : string | null};")]
        [InlineData("Nested : {[key: string] : (string | null)[] | null};")]
        [InlineData("GenericOfNullable : Generic<string | null>;")]
        [InlineData("GenericOfRequired : Generic<string>;")]
        [InlineData("WriteOnly : string | null;")]
        [InlineData("ObliviousText : string;")]
        [InlineData("ObliviousList : string[];")]
        [InlineData("ObliviousNumbers : (number | null)[];")]
        [InlineData("sync (required : string, optional : string | null) : Promise<string | null>;")]
        [InlineData("async (list : (string | null)[]) : Promise<string | null>;")]
        [InlineData("required (dto : Dto | null) : Promise<Dto>;")]
        [InlineData("nothing () : Promise<void>;")]
        public void Annotations_Are_Respected_By_Default(string expected) =>
            Assert.Contains(expected, Generate());

        [Theory]
        [InlineData("Optional : string;")]
        [InlineData(" List : string[];")]
        [InlineData("Map : {[key: string] : string};")]
        [InlineData("GenericOfNullable : Generic<string>;")]
        [InlineData("Number : number | null;")]
        [InlineData("Numbers : (number | null)[];")]
        [InlineData("sync (required : string, optional : string) : Promise<string>;")]
        public void Annotations_Are_Ignored_When_Disabled(string expected) =>
            Assert.Contains(expected, Generate(false));
    }
}
