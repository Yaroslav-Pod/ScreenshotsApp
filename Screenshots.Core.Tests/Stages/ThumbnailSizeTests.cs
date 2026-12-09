using Screenshots.Core.Stages;

namespace Screenshots.Core.Tests.Stages;

public sealed class ThumbnailSizeTests
{
    [Theory]
    [InlineData(2560, 1600, 1280, 800)]
    [InlineData(1280, 800, 1280, 800)]
    [InlineData(100, 50, 100, 50)]
    [InlineData(2560, 200, 2560, 200)]
    [InlineData(1, 1, 1, 1)]
    public void A_picture_is_scaled_down_to_the_pixel_limit_and_never_enlarged(int width, int height, int expectedWidth, int expectedHeight)
    {
        Assert.Equal((expectedWidth, expectedHeight), ThumbnailSize.For(width, height));
    }
}
