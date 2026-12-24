namespace slskd.Tests.Unit.Shares
{
    using slskd.Shares;
    using Xunit;

    public class ShareTests
    {
        [Theory]
        [InlineData(@"[Music]/data", "Music", "/data")]
        [InlineData(@"[Music]/data/[FLAC]", "Music", "/data/[FLAC]")]
        [InlineData(@"[Music]/data/[FLAC]/Album", "Music", "/data/[FLAC]/Album")]
        [InlineData(@"![Music]/data/[FLAC]/Album", "Music", "/data/[FLAC]/Album")]
        [InlineData(@"[Music]C:\data\[FLAC]\Album", "Music", @"C:\data\[FLAC]\Album")]
        [InlineData(@"/data/[FLAC]", "[FLAC]", "/data/[FLAC]")]
        public void Alias_Ends_At_First_Closing_Bracket(string raw, string alias, string localPath)
        {
            var share = new Share(raw);

            Assert.Equal(alias, share.Alias);
            Assert.Equal(alias, share.RemotePath);
            Assert.Equal(localPath, share.LocalPath);
        }
    }
}
