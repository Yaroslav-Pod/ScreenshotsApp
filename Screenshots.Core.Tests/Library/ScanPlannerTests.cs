using Screenshots.Core.Library;
using Screenshots.Core.Storage;

namespace Screenshots.Core.Tests.Library;

public sealed class ScanPlannerTests
{
    [Fact]
    public void A_mixed_scan_sorts_each_file_into_its_list()
    {
        var plan = ScanPlanner.Plan(
            [
                new DiskFile("same.png", 1, 1),
                new DiskFile("new.png", 2, 2),
                new DiskFile("edited.png", 3, 99),
            ],
            [
                new KnownImage(1, "same.png", 1, 1),
                new KnownImage(2, "edited.png", 3, 3),
                new KnownImage(3, "gone.png", 4, 4),
            ]);

        Assert.Equal(["new.png"], plan.Added.Select(f => f.Path));
        Assert.Equal([2L], plan.Changed.Select(c => c.Id));
        Assert.Equal([3L], plan.RemovedIds);
    }
}
