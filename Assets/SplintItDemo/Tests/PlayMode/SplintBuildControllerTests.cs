using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace SplintIt.Tests
{
    public class SplintBuildControllerTests
    {
        SplintRig rig;
        SplintBuildController c;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            rig = SplintRig.Build();
            c = rig.controller;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            rig.Destroy();
            yield return null;
        }

        IEnumerator BuildFullSplint()
        {
            rig.Release(rig.branch, rig.support);
            rig.Release(rig.jacket, rig.padding);
            rig.Release(rig.belt, rig.strapUpper);
            rig.Release(rig.scarf, rig.strapLower);
            yield return new WaitForSeconds(c.strapSettleSeconds + 0.3f);
        }

        [Test]
        public void BeginRound_StartsAtSupportStep_NoMistakes()
        {
            c.BeginRound(GameMode.Evaluation);
            Assert.IsTrue(c.Active);
            Assert.AreEqual(0, c.CurrentStepIndex);
            Assert.AreEqual(0, c.Mistakes);
            Assert.AreEqual(GameMode.Evaluation, c.Mode);
        }

        [UnityTest]
        public IEnumerator CorrectOrder_AdvancesEachStep_AndSucceeds()
        {
            c.BeginRound(GameMode.Evaluation);
            rig.Release(rig.branch, rig.support);
            Assert.AreEqual(ItemState.Positioned, rig.branch.State);
            Assert.AreEqual(1, c.CurrentStepIndex);
            rig.Release(rig.jacket, rig.padding);
            Assert.AreEqual(ItemState.Positioned, rig.jacket.State);
            Assert.AreEqual(2, c.CurrentStepIndex);
            rig.Release(rig.belt, rig.strapUpper);
            rig.Release(rig.scarf, rig.strapLower);
            Assert.AreEqual(2, c.CurrentStepIndex);
            yield return new WaitForSeconds(c.strapSettleSeconds + 0.3f);
            Assert.AreEqual(3, c.CurrentStepIndex);
            Assert.AreEqual(0, c.Mistakes);

            var r = c.Evaluate(false);
            Assert.IsTrue(r.success);
            Assert.AreEqual(0, r.problems.Count, string.Join(" | ", r.problems));
            Assert.AreEqual(3, r.stars);
        }

        [Test]
        public void PaddingBeforeSupport_IsMistake_AndReturnsToPrep()
        {
            c.BeginRound(GameMode.Evaluation);
            rig.Release(rig.jacket, rig.padding);
            Assert.AreEqual(1, c.Mistakes);
            Assert.IsNull(rig.padding.Occupant);
            Assert.AreEqual(ItemState.InPrepArea, rig.jacket.State);
            Assert.AreSame(rig.prep, rig.jacket.CurrentZone);
            Assert.AreEqual(0, c.CurrentStepIndex);
        }

        [Test]
        public void StrapBeforePadding_IsMistake_AndReturnsToPrep()
        {
            c.BeginRound(GameMode.Evaluation);
            rig.Release(rig.branch, rig.support);
            rig.Release(rig.belt, rig.strapUpper);
            Assert.AreEqual(1, c.Mistakes);
            Assert.IsNull(rig.strapUpper.Occupant);
            Assert.AreEqual(ItemState.InPrepArea, rig.belt.State);
            Assert.AreEqual(1, c.CurrentStepIndex);
        }

        [Test]
        public void StrapWithNoSupportOrPadding_IsMistake()
        {
            c.BeginRound(GameMode.Evaluation);
            rig.Release(rig.scarf, rig.strapLower);
            Assert.AreEqual(1, c.Mistakes);
            Assert.IsNull(rig.strapLower.Occupant);
        }

        [Test]
        public void DistractorOnPrepBoard_IsMistake_AndSentHome()
        {
            c.BeginRound(GameMode.Evaluation);
            Vector3 home = rig.phone.transform.position;
            rig.Release(rig.phone, rig.prep);
            Assert.AreEqual(1, c.Mistakes);
            Assert.AreEqual(ItemState.Available, rig.phone.State);
            Assert.IsNull(rig.phone.CurrentZone);
            Assert.Less(Vector3.Distance(home, rig.phone.transform.position), 0.01f);
        }

        [Test]
        public void DistractorOnArm_IsMistake_ZoneStaysEmpty()
        {
            c.BeginRound(GameMode.Evaluation);
            rig.Release(rig.phone, rig.support);
            Assert.AreEqual(1, c.Mistakes);
            Assert.IsNull(rig.support.Occupant);
            Assert.AreEqual(ItemState.Available, rig.phone.State);
        }

        [Test]
        public void WrongUsefulItemInZone_IsMistake()
        {
            c.BeginRound(GameMode.Evaluation);
            rig.Release(rig.jacket, rig.support);
            Assert.AreEqual(1, c.Mistakes);
            Assert.IsNull(rig.support.Occupant);
            rig.Release(rig.branch, rig.support);
            rig.Release(rig.belt, rig.padding);
            Assert.AreEqual(2, c.Mistakes);
            Assert.IsNull(rig.padding.Occupant);
        }

        [Test]
        public void UsefulItemOnPrepBoard_IsNotMistake()
        {
            c.BeginRound(GameMode.Evaluation);
            rig.Release(rig.branch, rig.prep);
            Assert.AreEqual(0, c.Mistakes);
            Assert.AreEqual(ItemState.InPrepArea, rig.branch.State);
        }

        [Test]
        public void MistakesAccumulate()
        {
            c.BeginRound(GameMode.Evaluation);
            rig.Release(rig.phone, rig.prep);
            rig.Release(rig.phone, rig.support);
            rig.Release(rig.jacket, rig.padding);
            Assert.AreEqual(3, c.Mistakes);
        }

        [Test]
        public void ReleaseWhenRoundInactive_IsIgnored()
        {
            rig.Release(rig.phone, rig.prep);
            Assert.AreEqual(0, c.Mistakes);
        }

        [Test]
        public void ReleaseWhilePaused_IsIgnored()
        {
            c.BeginRound(GameMode.Evaluation);
            c.SetPaused(true);
            rig.Release(rig.phone, rig.prep);
            rig.Release(rig.branch, rig.support);
            Assert.AreEqual(0, c.Mistakes);
            Assert.IsNull(rig.support.Occupant);
        }

        [TestCase(0f)]
        [TestCase(34f)]
        [TestCase(180f)]
        public void SupportPlacement_RoughlyAlongArm_SnapsAligned_NoMistake(float yaw)
        {
            c.BeginRound(GameMode.Evaluation);
            rig.Release(rig.branch, rig.support, Quaternion.Euler(0f, yaw, 0f));
            Assert.AreEqual(0, c.Mistakes);
            Assert.AreEqual(ItemState.Positioned, rig.branch.State);
            Vector3 axis = rig.branch.transform.TransformDirection(rig.branch.lengthAxis);
            Assert.Greater(Mathf.Abs(Vector3.Dot(axis, rig.support.transform.forward)), 0.999f);
        }

        [TestCase(36f)]
        [TestCase(80f)]
        [TestCase(140f)]
        public void SupportPlacement_AcrossArm_IsMistake_ReturnsToPrep(float yaw)
        {
            c.BeginRound(GameMode.Evaluation);
            rig.Release(rig.branch, rig.support, Quaternion.Euler(0f, yaw, 0f));
            Assert.AreEqual(1, c.Mistakes);
            Assert.AreEqual(ItemState.InPrepArea, rig.branch.State);
            Assert.IsNull(rig.support.Occupant);
        }

        [Test]
        public void SupportPlacement_TooShort_IsMistake_ReturnsToPrep()
        {
            c.BeginRound(GameMode.Evaluation);
            rig.branch.length = c.minSupportLength - 0.05f;
            rig.Release(rig.branch, rig.support);
            Assert.AreEqual(1, c.Mistakes);
            Assert.AreEqual(ItemState.InPrepArea, rig.branch.State);
            Assert.IsNull(rig.support.Occupant);
        }

        [UnityTest]
        public IEnumerator Strap_IsPartiallyWrapped_ThenSecuredAfterSettleTime()
        {
            c.BeginRound(GameMode.Evaluation);
            Assert.AreEqual(1f, c.strapSettleSeconds);
            rig.Release(rig.branch, rig.support);
            rig.Release(rig.jacket, rig.padding);
            rig.Release(rig.belt, rig.strapUpper);
            Assert.AreEqual(ItemState.PartiallyWrapped, rig.belt.State);
            yield return new WaitForSeconds(0.6f);
            Assert.AreEqual(ItemState.PartiallyWrapped, rig.belt.State);
            yield return new WaitForSeconds(0.7f);
            Assert.AreEqual(ItemState.Secured, rig.belt.State);
            Assert.AreEqual(2, c.CurrentStepIndex);
        }

        [UnityTest]
        public IEnumerator Strap_PickedUpBeforeSettle_IsNotSecured()
        {
            c.BeginRound(GameMode.Evaluation);
            rig.Release(rig.branch, rig.support);
            rig.Release(rig.jacket, rig.padding);
            rig.Release(rig.belt, rig.strapUpper);
            yield return new WaitForSeconds(0.4f);
            rig.belt.PickedUp?.Invoke(rig.belt);
            yield return new WaitForSeconds(1.0f);
            Assert.AreNotEqual(ItemState.Secured, rig.belt.State);
        }

        [UnityTest]
        public IEnumerator Strap_DoesNotSecureWhilePaused()
        {
            c.BeginRound(GameMode.Evaluation);
            rig.Release(rig.branch, rig.support);
            rig.Release(rig.jacket, rig.padding);
            rig.Release(rig.belt, rig.strapUpper);
            c.SetPaused(true);
            yield return new WaitForSeconds(1.3f);
            Assert.AreEqual(ItemState.PartiallyWrapped, rig.belt.State);
        }

        [UnityTest]
        public IEnumerator OneStrapOnly_FailsEvaluation()
        {
            c.BeginRound(GameMode.Evaluation);
            rig.Release(rig.branch, rig.support);
            rig.Release(rig.jacket, rig.padding);
            rig.Release(rig.belt, rig.strapUpper);
            yield return new WaitForSeconds(c.strapSettleSeconds + 0.3f);
            var r = c.Evaluate(false);
            Assert.IsFalse(r.success);
            Assert.AreEqual(0, r.stars);
            Assert.IsNotEmpty(r.nextSteps);
        }

        [Test]
        public void EmptyArm_FailsEvaluation_WithNextStep()
        {
            c.BeginRound(GameMode.Evaluation);
            var r = c.Evaluate(false);
            Assert.IsFalse(r.success);
            Assert.AreEqual(0, r.stars);
            Assert.AreEqual(1, r.nextSteps.Count);
        }

        [UnityTest]
        public IEnumerator CompleteButTimedOut_Fails()
        {
            c.BeginRound(GameMode.Evaluation);
            yield return BuildFullSplint();
            var r = c.Evaluate(true);
            Assert.IsFalse(r.success);
            Assert.IsTrue(r.timedOut);
            Assert.AreEqual(0, r.stars);
        }

        [UnityTest]
        public IEnumerator Stars_Integration_TimeAndMistakeBoundaries()
        {
            c.BeginRound(GameMode.Evaluation);
            yield return BuildFullSplint();

            rig.SetElapsed(90f);
            Assert.AreEqual(3, c.Evaluate(false).stars);
            rig.SetElapsed(91f);
            Assert.AreEqual(2, c.Evaluate(false).stars);

            rig.SetElapsed(10f);
            rig.Release(rig.phone, rig.prep);
            Assert.AreEqual(2, c.Evaluate(false).stars);
            rig.Release(rig.phone, rig.prep);
            Assert.AreEqual(2, c.Evaluate(false).stars);
            rig.Release(rig.phone, rig.prep);
            Assert.AreEqual(3, c.Mistakes);
            Assert.AreEqual(1, c.Evaluate(false).stars);
        }

        [UnityTest]
        public IEnumerator GuidedMode_UntimedTimer_HintsAndGhosts_NoStars()
        {
            c.BeginRound(GameMode.Guided);
            Assert.IsFalse(rig.timer.Timed);
            Assert.AreEqual(TimerState.Normal, rig.timer.State);
            Assert.IsTrue(rig.supportGhost.activeSelf);
            Assert.IsFalse(rig.paddingGhost.activeSelf);
            Assert.IsTrue(rig.branch.hintMarker.activeSelf);
            Assert.IsFalse(rig.jacket.hintMarker.activeSelf);
            Assert.IsFalse(rig.phone.hintMarker.activeSelf);

            rig.Release(rig.branch, rig.support);
            Assert.IsFalse(rig.supportGhost.activeSelf);
            Assert.IsTrue(rig.paddingGhost.activeSelf);
            Assert.IsTrue(rig.jacket.hintMarker.activeSelf);

            rig.Release(rig.jacket, rig.padding);
            Assert.IsTrue(rig.strapUpperGhost.activeSelf);
            Assert.IsTrue(rig.strapLowerGhost.activeSelf);
            Assert.IsTrue(rig.belt.hintMarker.activeSelf);
            Assert.IsTrue(rig.scarf.hintMarker.activeSelf);

            rig.Release(rig.belt, rig.strapUpper);
            rig.Release(rig.scarf, rig.strapLower);
            yield return new WaitForSeconds(c.strapSettleSeconds + 0.3f);
            var r = c.Evaluate(false);
            Assert.IsTrue(r.success);
            Assert.AreEqual(GameMode.Guided, r.mode);
            Assert.AreEqual(0, r.stars);
        }

        [Test]
        public void GuidedMode_MistakesStillCounted()
        {
            c.BeginRound(GameMode.Guided);
            rig.Release(rig.phone, rig.support);
            rig.Release(rig.jacket, rig.padding);
            Assert.AreEqual(2, c.Mistakes);
        }

        [Test]
        public void EvaluationMode_CountdownTimer_NoHintsOrGhosts()
        {
            c.BeginRound(GameMode.Evaluation);
            Assert.IsTrue(rig.timer.Timed);
            Assert.AreEqual(150f, rig.timer.durationSeconds);
            Assert.AreEqual(TimerState.Normal, rig.timer.State);
            Assert.IsFalse(rig.supportGhost.activeSelf);
            foreach (var it in c.items) Assert.IsFalse(it.hintMarker.activeSelf, it.displayName);
            rig.Release(rig.branch, rig.support);
            Assert.IsFalse(rig.paddingGhost.activeSelf);
            Assert.IsFalse(rig.jacket.hintMarker.activeSelf);
        }

        [Test]
        public void GetHint_CountsHintsUsed()
        {
            c.BeginRound(GameMode.Evaluation);
            c.GetHint();
            c.GetHint();
            Assert.AreEqual(2, c.HintsUsed);
            Assert.AreEqual(2, c.Evaluate(false).hintsUsed);
        }

        [UnityTest]
        public IEnumerator BeginRound_ResetsPreviousRound()
        {
            c.BeginRound(GameMode.Evaluation);
            rig.Release(rig.phone, rig.prep);
            yield return BuildFullSplint();
            c.BeginRound(GameMode.Guided);
            Assert.AreEqual(0, c.Mistakes);
            Assert.AreEqual(0, c.CurrentStepIndex);
            Assert.IsNull(rig.support.Occupant);
            Assert.AreEqual(ItemState.Available, rig.belt.State);
        }

        // ---- FindZoneUnder preference: accepting zones win over the nearest one ----

        void Drop(SplintItem item, Vector3 position)
        {
            item.transform.SetPositionAndRotation(position, Quaternion.identity);
            item.Released?.Invoke(item);
        }

        [Test]
        public void StrapDroppedInsideSupportZone_LandsOnStrapZone_NoMistake()
        {
            c.BeginRound(GameMode.Evaluation);
            rig.Release(rig.branch, rig.support);
            rig.Release(rig.jacket, rig.padding);
            Vector3 s = rig.support.transform.position;
            rig.strapUpper.transform.position = s + new Vector3(0f, 0f, 0.10f);

            Drop(rig.belt, s + new Vector3(0f, 0f, 0.03f));   // nearer the support zone, but inside the strap zone too
            Assert.AreEqual(0, c.Mistakes);
            Assert.AreSame(rig.belt, rig.strapUpper.Occupant);
            Assert.AreSame(rig.branch, rig.support.Occupant);
            Assert.AreEqual(ItemState.PartiallyWrapped, rig.belt.State);
        }

        [Test]
        public void DistractorInOverlap_NearestZoneWins_IsMistake()
        {
            c.BeginRound(GameMode.Evaluation);
            Vector3 s = rig.support.transform.position;
            rig.strapUpper.transform.position = s + new Vector3(0f, 0f, 0.10f);
            Drop(rig.phone, s + new Vector3(0f, 0f, 0.03f));
            Assert.AreEqual(1, c.Mistakes);
            Assert.IsNull(rig.support.Occupant);
            Assert.IsNull(rig.strapUpper.Occupant);
        }

        [Test]
        public void StrapOutsideAnyStrapZone_InsideSupportZone_IsWrongSpotMistake()
        {
            c.BeginRound(GameMode.Evaluation);
            rig.Release(rig.branch, rig.support);
            rig.Release(rig.jacket, rig.padding);
            Drop(rig.belt, rig.support.transform.position + new Vector3(0f, 0f, 0.05f));
            Assert.AreEqual(1, c.Mistakes);
            Assert.AreSame(rig.branch, rig.support.Occupant);
            Assert.IsNull(rig.strapUpper.Occupant);
        }

        [Test]
        public void StrapPrefersTheFreeStrapZone()
        {
            c.BeginRound(GameMode.Evaluation);
            rig.Release(rig.branch, rig.support);
            rig.Release(rig.jacket, rig.padding);
            Vector3 u = rig.strapUpper.transform.position;
            rig.strapLower.transform.position = u + new Vector3(0f, 0f, 0.18f);
            rig.Release(rig.scarf, rig.strapUpper);
            Drop(rig.belt, u + new Vector3(0f, 0f, 0.07f));     // closer to the occupied upper zone
            Assert.AreEqual(0, c.Mistakes);
            Assert.AreSame(rig.scarf, rig.strapUpper.Occupant);
            Assert.AreSame(rig.belt, rig.strapLower.Occupant);
        }

        [Test]
        public void ReleasedInMidAir_BecomesDynamic()
        {
            c.BeginRound(GameMode.Evaluation);
            rig.Release(rig.branch, rig.prep);
            Assert.IsTrue(rig.branch.GetComponent<Rigidbody>().isKinematic);
            Drop(rig.branch, new Vector3(-20f, 1f, 0f));        // nowhere near a zone, above the floor
            Assert.IsFalse(rig.branch.GetComponent<Rigidbody>().isKinematic);
            Assert.AreEqual(0, c.Mistakes);
        }

        [UnityTest]
        public IEnumerator ItemOnTheFloor_IsSentHome()
        {
            c.BeginRound(GameMode.Evaluation);
            Vector3 home = rig.phone.transform.position;
            rig.phone.transform.position = new Vector3(3f, 0.05f, 3f);
            yield return new WaitForSeconds(c.straySeconds + 0.3f);
            Assert.Less(Vector3.Distance(home, rig.phone.transform.position), 0.01f);
            Assert.AreEqual(0, c.Mistakes);
        }

        [Test]
        public void EndRound_StopsTimer_AndDeactivates()
        {
            c.BeginRound(GameMode.Evaluation);
            c.EndRound();
            Assert.IsFalse(c.Active);
            Assert.AreEqual(TimerState.Idle, rig.timer.State);
        }
    }
}
