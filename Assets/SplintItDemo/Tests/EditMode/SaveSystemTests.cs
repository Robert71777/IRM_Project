using System.IO;
using NUnit.Framework;

namespace SplintIt.Tests
{
    public class SaveSystemTests
    {
        string dir;
        string path;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "SplintItTests_" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, "splintit_save.json");
            SaveSystem.ResetState(path);
        }

        [TearDown]
        public void TearDown()
        {
            SaveSystem.ResetState(null);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        static EvaluationResult Result(bool success, int mistakes, int stars, float seconds, GameMode mode = GameMode.Evaluation)
        {
            return new EvaluationResult { success = success, mistakes = mistakes, stars = stars, secondsUsed = seconds, mode = mode };
        }

        [Test]
        public void MissingFile_LoadsDefaults_NotTemporary()
        {
            SaveSystem.Load();
            Assert.IsFalse(SaveSystem.Temporary);
            Assert.AreEqual("", SaveSystem.Message);
            Assert.AreEqual(0, SaveSystem.Data.records.Count);
        }

        [Test]
        public void RecordEvaluation_RoundTripsThroughFile()
        {
            SaveSystem.RecordEvaluation(Result(true, 1, 2, 80f), "Hiking");
            Assert.IsTrue(File.Exists(path));

            SaveSystem.ResetState(path);
            var rec = SaveSystem.GetRecord("Hiking", GameMode.Evaluation);
            Assert.IsNotNull(rec);
            Assert.IsTrue(rec.completed);
            Assert.AreEqual(1, rec.plays);
            Assert.AreEqual(2, rec.bestStars);
            Assert.AreEqual(80f, rec.bestTime);
            Assert.AreEqual(1, rec.fewestMistakes);
        }

        [Test]
        public void Preferences_RoundTripThroughFile()
        {
            SaveSystem.Load();
            SaveSystem.Data.volume = 0.25f;
            SaveSystem.Data.seated = true;
            SaveSystem.Data.dominantRight = false;
            SaveSystem.SavePreferences();

            SaveSystem.ResetState(path);
            SaveSystem.Load();
            Assert.AreEqual(0.25f, SaveSystem.Data.volume);
            Assert.IsTrue(SaveSystem.Data.seated);
            Assert.IsFalse(SaveSystem.Data.dominantRight);
        }

        [Test]
        public void BestValues_KeepBest_FailureDoesNotErase()
        {
            SaveSystem.RecordEvaluation(Result(true, 0, 3, 50f), "Hiking");
            SaveSystem.RecordEvaluation(Result(true, 2, 2, 90f), "Hiking");
            SaveSystem.RecordEvaluation(Result(false, 5, 0, 150f), "Hiking");

            SaveSystem.ResetState(path);
            var rec = SaveSystem.GetRecord("Hiking", GameMode.Evaluation);
            Assert.AreEqual(3, rec.plays);
            Assert.IsTrue(rec.completed);
            Assert.AreEqual(3, rec.bestStars);
            Assert.AreEqual(50f, rec.bestTime);
            Assert.AreEqual(0, rec.fewestMistakes);
        }

        [Test]
        public void GuidedResults_AreNeverRecorded()
        {
            SaveSystem.RecordEvaluation(Result(true, 0, 0, 30f, GameMode.Guided), "Hiking");
            Assert.IsFalse(File.Exists(path));
            Assert.IsNull(SaveSystem.GetRecord("Hiking", GameMode.Guided));
            Assert.IsNull(SaveSystem.GetRecord("Hiking", GameMode.Evaluation));
        }

        [Test]
        public void ScenariosAreKeyedSeparately()
        {
            SaveSystem.RecordEvaluation(Result(true, 0, 3, 40f), "Hiking");
            SaveSystem.RecordEvaluation(Result(false, 1, 0, 150f), "Kitchen");
            Assert.IsTrue(SaveSystem.GetRecord("Hiking", GameMode.Evaluation).completed);
            Assert.IsFalse(SaveSystem.GetRecord("Kitchen", GameMode.Evaluation).completed);
        }

        [TestCase("{ this is not json")]
        [TestCase("")]
        public void CorruptFile_RunsTemporary_AndLeavesFileUntouched(string content)
        {
            File.WriteAllText(path, content);
            SaveSystem.Load();
            Assert.IsTrue(SaveSystem.Temporary);
            Assert.IsNotEmpty(SaveSystem.Message);
            Assert.AreEqual(0, SaveSystem.Data.records.Count);

            SaveSystem.RecordEvaluation(Result(true, 0, 3, 40f), "Hiking");
            SaveSystem.SavePreferences();
            Assert.AreEqual(content, File.ReadAllText(path));
        }

        [Test]
        public void TemporaryMode_NeverWrites()
        {
            SaveSystem.Temporary = true;
            SaveSystem.RecordEvaluation(Result(true, 0, 3, 40f), "Hiking");
            SaveSystem.SavePreferences();
            Assert.IsFalse(File.Exists(path));
        }
    }
}
