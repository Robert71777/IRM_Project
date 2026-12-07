using NUnit.Framework;

namespace SplintIt.Tests
{
    public class StarCalculationTests
    {
        const float ThreeStarFraction = 0.40f;

        static int Stars(GameMode mode, bool success, int mistakes, float fraction)
        {
            return SplintBuildController.ComputeStars(mode, success, mistakes, fraction, ThreeStarFraction);
        }

        [Test]
        public void ThreeStars_NoMistakes_ExactlyFortyPercentLeft()
        {
            Assert.AreEqual(3, Stars(GameMode.Evaluation, true, 0, 0.40f));
            Assert.AreEqual(3, Stars(GameMode.Evaluation, true, 0, 60f / 150f));
        }

        [Test]
        public void ThreeStars_NoMistakes_PlentyOfTimeLeft()
        {
            Assert.AreEqual(3, Stars(GameMode.Evaluation, true, 0, 1f));
        }

        [Test]
        public void TwoStars_NoMistakes_JustUnderFortyPercentLeft()
        {
            Assert.AreEqual(2, Stars(GameMode.Evaluation, true, 0, 0.3999f));
            Assert.AreEqual(2, Stars(GameMode.Evaluation, true, 0, 59f / 150f));
            Assert.AreEqual(2, Stars(GameMode.Evaluation, true, 0, 0f));
        }

        [Test]
        public void TwoStars_OneOrTwoMistakes_RegardlessOfTime()
        {
            Assert.AreEqual(2, Stars(GameMode.Evaluation, true, 1, 1f));
            Assert.AreEqual(2, Stars(GameMode.Evaluation, true, 2, 1f));
            Assert.AreEqual(2, Stars(GameMode.Evaluation, true, 2, 0f));
        }

        [Test]
        public void OneStar_ThreeOrMoreMistakes()
        {
            Assert.AreEqual(1, Stars(GameMode.Evaluation, true, 3, 1f));
            Assert.AreEqual(1, Stars(GameMode.Evaluation, true, 10, 0.9f));
        }

        [Test]
        public void ZeroStars_WhenFailed()
        {
            Assert.AreEqual(0, Stars(GameMode.Evaluation, false, 0, 1f));
            Assert.AreEqual(0, Stars(GameMode.Evaluation, false, 5, 0f));
        }

        [Test]
        public void ZeroStars_InGuidedModeEvenWhenPerfect()
        {
            Assert.AreEqual(0, Stars(GameMode.Guided, true, 0, 1f));
        }
    }
}
