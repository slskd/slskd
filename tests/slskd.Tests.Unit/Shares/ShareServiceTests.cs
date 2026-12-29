namespace slskd.Tests.Unit.Shares
{
    using System;
    using System.Threading.Tasks;
    using Moq;
    using slskd.Shares;
    using Soulseek;
    using Xunit;

    public class ShareServiceTests
    {
        public class ListDirectoryAsync
        {
            [Theory]
            [InlineData(null)]
            [InlineData("")]
            [InlineData(" ")]
            [InlineData("\t")]
            public async Task Throws_When_Directory_Is_Null_Or_White_Space(string directory)
            {
                var (service, repository) = GetFixture();

                var ex = await Record.ExceptionAsync(() => service.ListDirectoryAsync(directory));

                Assert.IsAssignableFrom<ArgumentException>(ex);
                Assert.Equal("directory", ((ArgumentException)ex).ParamName);

                repository.Verify(r => r.ListFiles(It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
            }

            [Fact]
            public async Task Returns_Files_When_Directory_Is_Given()
            {
                var (service, repository) = GetFixture();

                repository
                    .Setup(r => r.ListFiles(@"share\folder", false))
                    .Returns([new File(1, "a.mp3", 1, "mp3")]);

                var result = await service.ListDirectoryAsync(@"share\folder");

                Assert.Equal(@"share\folder", result.Name);
                Assert.Equal("a.mp3", Assert.Single(result.Files).Filename);
            }
        }

        private static (ShareService Service, Mock<IShareRepository> Repository) GetFixture()
        {
            var repository = new Mock<IShareRepository>();

            var factory = new Mock<IShareRepositoryFactory>();
            factory.Setup(f => f.CreateFromHost(It.IsAny<string>())).Returns(repository.Object);

            var scanner = new Mock<IShareScanner>();
            scanner.Setup(s => s.StateMonitor).Returns(new ManagedState<SharedFileCacheState>());

            var service = new ShareService(
                fileService: null,
                shareRepositoryFactory: factory.Object,
                optionsMonitor: new TestOptionsMonitor<Options>(new Options()),
                scanner: scanner.Object);

            return (service, repository);
        }
    }
}
