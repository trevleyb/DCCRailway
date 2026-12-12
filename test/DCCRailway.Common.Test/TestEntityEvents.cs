using DCCRailway.Common.Entities;
using DCCRailway.Common.Types;

namespace DCCRailway.Common.Test;

[TestFixture]
public class TestEntityEvents {
    [Test]
    public void TestThatEntityRepositoryIsEventingChanges() {
        var propertyChanged   = false;
        var repositoryChanged = false;
        var locomotives       = CreateTestLocomotives();
        locomotives.CollectionChanged += (sender, args) => repositoryChanged = true;

        propertyChanged = false;
        var addedLoco = locomotives.Add(new Locomotive { Name = "Train06" });
        Assert.That(repositoryChanged, Is.True); // Property Is not changed on Add/Remove
        Assert.That(propertyChanged, Is.False);  // Property Is not changed on Add/Remove

        var locomotive = locomotives.GetByName("Train01");
        Assert.That(locomotive, Is.Not.Null);
        locomotive.PropertyChanged += (sender, args) => propertyChanged = true;

        propertyChanged = false;
        locomotive.Name = "Train09";
        Assert.That(propertyChanged, Is.True);

        propertyChanged    = false;
        locomotive.Address = new DCCAddress(345);
        Assert.That(propertyChanged, Is.True);

        propertyChanged      = false;
        locomotive.Direction = DCCDirection.Reverse;
        Assert.That(propertyChanged, Is.True);

        propertyChanged      = false;
        locomotive.Direction = DCCDirection.Stop;
        Assert.That(propertyChanged, Is.True);

        propertyChanged = false;
        locomotives.Delete(locomotive.Id);
    }

    private Locomotives CreateTestLocomotives() {
        var locomotives = new Locomotives();
        locomotives.Add(new Locomotive { Name = "Train01" });
        locomotives.Add(new Locomotive { Name = "Train02" });
        locomotives.Add(new Locomotive { Name = "Train03" });
        locomotives.Add(new Locomotive { Name = "Train04" });
        locomotives.Add(new Locomotive { Name = "Train05" });

        return locomotives;
    }
}