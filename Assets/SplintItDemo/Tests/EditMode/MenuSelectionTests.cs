using NUnit.Framework;

namespace SplintIt.Tests
{
    public class MenuSelectionTests
    {
        [SetUp]
        public void SetUp() { MenuSelection.Clear(); }

        [TearDown]
        public void TearDown() { MenuSelection.Clear(); }

        [Test]
        public void StartsWithNothingPending()
        {
            GameMode m;
            Assert.IsFalse(MenuSelection.HasPending);
            Assert.IsFalse(MenuSelection.TryConsume("hiking", out m));
        }

        [Test]
        public void Select_ThenConsume_ReturnsModeOnce()
        {
            MenuSelection.Select("park", GameMode.Evaluation);
            Assert.IsTrue(MenuSelection.HasPending);
            GameMode m;
            Assert.IsTrue(MenuSelection.TryConsume("park", out m));
            Assert.AreEqual(GameMode.Evaluation, m);
            Assert.IsFalse(MenuSelection.HasPending);
            Assert.IsFalse(MenuSelection.TryConsume("park", out m), "a selection is consumed only once");
        }

        [Test]
        public void Consume_IsCaseInsensitive()
        {
            MenuSelection.Select("hiking", GameMode.Guided);
            GameMode m;
            Assert.IsTrue(MenuSelection.TryConsume("Hiking", out m));
            Assert.AreEqual(GameMode.Guided, m);
        }

        [Test]
        public void OtherScenario_DoesNotConsume()
        {
            MenuSelection.Select("car", GameMode.Evaluation);
            GameMode m;
            Assert.IsFalse(MenuSelection.TryConsume("hiking", out m));
            Assert.IsTrue(MenuSelection.HasPending, "a selection for another scenario stays pending");
            Assert.IsTrue(MenuSelection.TryConsume("car", out m));
        }

        [Test]
        public void EmptyId_IsNotPending()
        {
            MenuSelection.Select("", GameMode.Evaluation);
            Assert.IsFalse(MenuSelection.HasPending);
            GameMode m;
            Assert.IsFalse(MenuSelection.TryConsume("", out m));
            Assert.IsFalse(MenuSelection.TryConsume(null, out m));
        }

        [Test]
        public void ScenarioTable_MapsIdsToScenes()
        {
            Assert.AreEqual("HikingDemo", MenuSelection.SceneFor("hiking"));
            Assert.AreEqual("Park", MenuSelection.SceneFor("park"));
            Assert.AreEqual("CarBreakdown", MenuSelection.SceneFor("car"));
            Assert.IsNull(MenuSelection.SceneFor("moon"));
            Assert.AreEqual(3, MenuSelection.Scenarios.Length);
            foreach (var s in MenuSelection.Scenarios)
            {
                Assert.IsFalse(string.IsNullOrEmpty(s.title));
                Assert.AreEqual(s.scene, MenuSelection.SceneFor(s.id));
            }
        }

        [Test]
        public void VolumeStep_ClampsAndRoundsToTenths()
        {
            Assert.AreEqual(0.9f, MenuPrefs.Step(0.8f, 1), 1e-4f);
            Assert.AreEqual(1f, MenuPrefs.Step(1f, 1), 1e-4f);
            Assert.AreEqual(0f, MenuPrefs.Step(0.04f, -1), 1e-4f);
            Assert.AreEqual(0.5f, MenuPrefs.Step(0.43f, 1), 1e-4f);
        }
    }
}
