namespace slskd.Tests.Unit
{
    using System.Collections.Generic;
    using System.Net;
    using System.Runtime.CompilerServices;
    using System.Threading.Tasks;
    using Moq;
    using Serilog;
    using slskd.Shares;
    using slskd.Users;
    using Xunit;

    public class ApplicationTests
    {
        public class DirectoryContentsResponseResolver
        {
            [Theory]
            [InlineData(null)]
            [InlineData("")]
            [InlineData(" ")]
            public async Task Returns_Empty_Directory_When_Directory_Is_Null_Or_White_Space(string directory)
            {
                var (application, shares) = GetFixture();

                var result = await application.InvokeMethod<Task<IEnumerable<Soulseek.Directory>>>(
                    "DirectoryContentsResponseResolver",
                    "username",
                    new IPEndPoint(IPAddress.Loopback, 1),
                    1,
                    directory);

                var dir = Assert.Single(result);

                Assert.Equal(directory, dir.Name);
                Assert.Empty(dir.Files);

                shares.Verify(s => s.ListDirectoryAsync(It.IsAny<string>()), Times.Never);
            }
        }

        private static (Application Application, Mock<IShareService> Shares) GetFixture()
        {
            var shares = new Mock<IShareService>();

            // if the input makes it past the guard, return a file so that the test fails
            shares
                .Setup(s => s.ListDirectoryAsync(It.IsAny<string>()))
                .ReturnsAsync((string directory) => new Soulseek.Directory(directory, [new Soulseek.File(1, "a.mp3", 1, "mp3")]));

            // skip the constructor; it registers process-wide signal handlers and subscribes to static clock events
            var application = (Application)RuntimeHelpers.GetUninitializedObject(typeof(Application));

            application.SetProperty("Log", new Mock<ILogger>().Object);
            application.SetProperty("Users", new Mock<IUserService>().Object);
            application.SetProperty("Shares", shares.Object);

            return (application, shares);
        }
    }
}
