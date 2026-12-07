using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace SplintIt.Tests
{
    public class RoundTimerTests
    {
        GameObject go;
        RoundTimer timer;

        [SetUp]
        public void SetUp()
        {
            go = new GameObject("TimerTest");
            timer = go.AddComponent<RoundTimer>();
        }

        [TearDown]
        public void TearDown()
        {
            Object.Destroy(go);
        }

        [Test]
        public void StartsIdle()
        {
            Assert.AreEqual(TimerState.Idle, timer.State);
        }

        [UnityTest]
        public IEnumerator Countdown_GoesNormal_Low_Expired()
        {
            timer.durationSeconds = 0.8f;
            timer.lowTimeSeconds = 0.4f;
            int expiredCount = 0;
            timer.Expired += () => expiredCount++;

            timer.StartCountdown();
            Assert.IsTrue(timer.Timed);
            Assert.AreEqual(TimerState.Normal, timer.State);
            yield return null;
            Assert.AreEqual(TimerState.Normal, timer.State);

            float t = 0f;
            while (timer.State == TimerState.Normal && t < 2f) { t += Time.deltaTime; yield return null; }
            Assert.AreEqual(TimerState.Low, timer.State);
            Assert.LessOrEqual(timer.Remaining, 0.4f);
            Assert.Greater(timer.Remaining, 0f);

            t = 0f;
            while (timer.State == TimerState.Low && t < 2f) { t += Time.deltaTime; yield return null; }
            Assert.AreEqual(TimerState.Expired, timer.State);
            Assert.AreEqual(0f, timer.Remaining);
            Assert.AreEqual(1, expiredCount);

            yield return null;
            yield return null;
            Assert.AreEqual(1, expiredCount);
            Assert.AreEqual(TimerState.Expired, timer.State);
        }

        [UnityTest]
        public IEnumerator Untimed_NeverGoesLowOrExpires()
        {
            timer.durationSeconds = 0.2f;
            timer.lowTimeSeconds = 0.1f;
            timer.StartUntimed();
            Assert.IsFalse(timer.Timed);
            yield return new WaitForSeconds(0.5f);
            Assert.AreEqual(TimerState.Normal, timer.State);
            Assert.Greater(timer.Elapsed, 0.3f);
        }

        [UnityTest]
        public IEnumerator Paused_DoesNotAdvance()
        {
            timer.StartCountdown();
            yield return null;
            timer.SetPaused(true);
            float before = timer.Elapsed;
            yield return new WaitForSeconds(0.3f);
            Assert.AreEqual(before, timer.Elapsed);
            timer.SetPaused(false);
            yield return new WaitForSeconds(0.1f);
            Assert.Greater(timer.Elapsed, before);
        }

        [Test]
        public void Stop_ReturnsToIdle()
        {
            timer.StartCountdown();
            timer.Stop();
            Assert.AreEqual(TimerState.Idle, timer.State);
        }

        [Test]
        public void Restart_ResetsElapsed()
        {
            timer.StartCountdown();
            timer.StartCountdown();
            Assert.AreEqual(0f, timer.Elapsed);
            Assert.AreEqual(timer.durationSeconds, timer.Remaining);
        }

        [Test]
        public void Defaults_Match150sRoundWith30sLowWarning()
        {
            Assert.AreEqual(150f, timer.durationSeconds);
            Assert.AreEqual(30f, timer.lowTimeSeconds);
        }
    }
}
