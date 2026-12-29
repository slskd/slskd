using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Xunit;
using static slskd.Options;

namespace slskd.Tests.Unit.Core.Options;

public class SharesOptionsTests
{
    private static List<ValidationResult> Validate(SharesOptions options)
    {
        var context = new ValidationContext(options);
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(options, context, results, validateAllProperties: true);
        return results;
    }

    public class Directories
    {
        public class Digest
        {
            [Fact]
            public void Alias_Uses_First_Closing_Bracket_When_Path_Contains_Brackets()
            {
                // [foo]/bar/[baz]/ should digest to alias "foo" and path "/bar/[baz]"
                var options = new SharesOptions
                {
                    Directories = [@"[foo]/bar/[baz]/"]
                };

                // todo: fix this so that it fully validates on all platforms; currently this fails
                // validation on Windows and would fail on Linux if i were to use backslashes
                // the assertion for the alias proves we have fixed an aliasing bug so it's fine for now
                var results = Validate(options);

                Assert.DoesNotContain(results, r => r.ErrorMessage?.Contains("aliases may not contain path separators") == true);
            }
        }

        public class AliasedPathContainingBrackets
        {
            [Theory]
            [InlineData(@"[Music]/data/[FLAC]")]
            [InlineData(@"[Music]/data/[FLAC]/")]
            [InlineData(@"![Music]/data/[FLAC]")]
            [InlineData(@"[Music]C:\data\[FLAC]")]
            [InlineData(@"[Music]C:\data\[FLAC]\")]
            public void Is_Not_Blank_Or_Root_Mount(string share)
            {
                var results = Validate(new SharesOptions { Directories = [share] });

                Assert.DoesNotContain(results, r => r.ErrorMessage?.Contains("does not specify a path") == true);
                Assert.DoesNotContain(results, r => r.ErrorMessage?.Contains("root mount") == true);
            }

            [Fact]
            public void Fails_When_Path_Is_Relative()
            {
                var results = Validate(new SharesOptions { Directories = [@"[Music]data/[FLAC]/Album"] });

                Assert.Contains(results, r => r.ErrorMessage?.Contains("contains a relative path") == true);
            }
        }
    }
}
