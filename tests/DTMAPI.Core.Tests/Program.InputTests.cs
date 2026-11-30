#pragma warning disable CS0618 // Frozen compatibility contracts are intentionally exercised.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using DTMAPI.Abstractions;
using DTMAPI.Core.Diagnostics;
using DTMAPI.Core.Logging;
using DTMAPI.Core.Manifesting;
using DTMAPI.Core.Runtime;
using DTMAPI.Core.Services;
using DTMAPI.ModConfigMenu;

namespace DTMAPI.UnitTests
{
    internal static partial class Program
    {

        private static void InputKeybindParserCanonicalizesAliasesAndChords()
        {
            Assert(DtmButton.Normalize("Plus") == "Equals", "Plus should canonicalize to the physical Equals key.");
            Assert(DtmButton.Normalize("Equals") == "Equals", "Equals should stay canonical.");
            Assert(DtmButton.Normalize("KeypadPlus") == "KeypadPlus", "KeypadPlus should remain physically distinct.");
            Assert(DtmButton.Normalize("1") == "Alpha1", "Digit shorthand should canonicalize to Unity-style Alpha keys.");
            Assert(DtmKeybindList.Parse("Plus, Equals, KeypadPlus").ToString() == "Equals, KeypadPlus", "Duplicate physical aliases should collapse inside a keybind list.");
            Assert(DtmKeybindList.Parse("Ctrl+F6").ToString() == "Control+F6", "Generic modifier aliases should stay logical so either physical side can trigger.");
            Assert(DtmKeybindList.Parse("LeftCtrl+F6").ToString() == "LeftControl+F6", "Explicit left-side modifiers should stay side-specific.");
            Assert(DtmKeybindList.Parse("").ToString() == "None", "Blank keybinds should canonicalize to None.");
        }

        private static void InputScopeGatesSamplingAndDispatch()
        {
            foreach (DtmInputScope scope in new[] { DtmInputScope.Title, DtmInputScope.SaveLoaded, DtmInputScope.Gameplay })
            {
                var input = new InputService();
                IInputHelper owner = input.CreateOwnerBound("DTMAPI.Tests.InputScope");
                owner.RegisterKeybind("title", "Y", DtmInputScope.Title);
                owner.RegisterKeybind("save", "Escape", DtmInputScope.SaveLoaded);
                owner.RegisterKeybind("gameplay", "F6", DtmInputScope.Gameplay);
                string[] expected = scope == DtmInputScope.Title ? new[] { "Y" }
                    : scope == DtmInputScope.SaveLoaded ? new[] { "Escape" }
                    : new[] { "Escape", "F6" };
                var audience = InputAudienceSnapshot.Normal(scope);
                Assert(input.GetButtonsToSample(audience).SequenceEqual(expected), "A fresh scope should sample only its eligible keybinds.");
                int keybindPressed = 0;
                input.RecordFrame(
                    audience,
                    new[] { new InputButtonSample(expected[0], true, true, false) },
                    (_, _) => { keybindPressed++; });
                Assert(keybindPressed == 1, "An eligible keybind should dispatch exactly once in its scope.");
            }
        }

        private static void InputSuppressionIsButtonScopedWithinFrame()
        {
            var input = new InputService();
            IInputHelper owner = input.CreateOwnerBound("DTMAPI.Tests.InputSuppressionScope");
            owner.RegisterKeybind("Escape", "Escape");
            owner.RegisterKeybind("Y", "Y");
            input.Suppress("Escape");

            var pressed = new List<string>();
            input.RecordFrame(
                InputAudienceSnapshot.Normal(DtmInputScope.Gameplay),
                new[]
                {
                    new InputButtonSample("Escape", true, true, false),
                    new InputButtonSample("Y", true, true, false)
                },
                (binding, _) => pressed.Add(binding.TriggerButton));

            Assert(pressed.SequenceEqual(new[] { "Y" }), "Suppressing an Escape close edge must leave a simultaneous Y edge available to its ordinary input owner.");
            Assert(!owner.WasPressed("Escape") && owner.WasPressed("Y"), "One-frame suppression must remain button-scoped in helper state.");
        }

        private static void InputPressedEdgeDispatchesWhenAlreadyReleased()
        {
            var input = new InputService();
            IInputHelper owner = input.CreateOwnerBound("DTMAPI.Tests.ShortTap");
            owner.RegisterKeybind("console", "Y", DtmInputScope.Gameplay);
            int keybindPressed = 0;

            input.RecordFrame(
                InputAudienceSnapshot.Normal(DtmInputScope.Gameplay),
                new[] { new InputButtonSample("Y", false, true, true) },
                (dispatch, _) => { keybindPressed++; });

            Assert(keybindPressed == 1, "A single-key keybind should consume PressedEdge even when IsDownNow is false.");
            Assert(owner.WasPressed("Y") && !owner.IsDown("Y"), "Short-tap state should expose pressed-this-frame without sticking down-state.");
        }

        private static void InputRapidRetapDispatchesSecondPress()
        {
            var input = new InputService();
            IInputHelper owner = input.CreateOwnerBound("DTMAPI.Tests.RapidRetap");
            owner.RegisterKeybind("console", "Y", DtmInputScope.Gameplay);
            int keybindPressed = 0;

            input.RecordFrame(
                InputAudienceSnapshot.Normal(DtmInputScope.Gameplay),
                new[] { new InputButtonSample("Y", true, true, false) },
                (dispatch, _) => { keybindPressed++; });
            input.ClearFrame();

            input.RecordFrame(
                InputAudienceSnapshot.Normal(DtmInputScope.Gameplay),
                new[] { new InputButtonSample("Y", true, true, false) },
                (dispatch, _) => { keybindPressed++; });

            Assert(keybindPressed == 2, "A second native pressed edge should dispatch even if Core still believed the key was held.");
            Assert(owner.IsKeybindDown("console"), "Rapid retap with final down-state should remain tracked as down.");
        }

        private static void InputKeybindChordUsesPressedEdge()
        {
            var input = new InputService();
            IInputHelper owner = input.CreateOwnerBound("DTMAPI.Tests.Chord");
            owner.RegisterKeybind("toggle", "Ctrl+F6", DtmInputScope.Gameplay);
            int keybindPressed = 0;

            input.RecordFrame(
                InputAudienceSnapshot.Normal(DtmInputScope.Gameplay),
                new[] { new InputButtonSample("Control", true, true, false) },
                (dispatch, _) => { keybindPressed++; });
            input.ClearFrame();

            input.RecordFrame(
                InputAudienceSnapshot.Normal(DtmInputScope.Gameplay),
                new[]
                {
                    new InputButtonSample("Control", true, false, false),
                    new InputButtonSample("F6", true, true, false)
                },
                (dispatch, _) => { keybindPressed++; });

            Assert(keybindPressed == 1, "A chord should dispatch only when all buttons are down and at least one member has PressedEdge.");
            Assert(owner.WasKeybindPressed("toggle"), "Chord pressed state should be exposed through owner-bound input.");
        }

        private static void InputKeybindChordShortTapDispatchesPressed()
        {
            var input = new InputService();
            IInputHelper owner = input.CreateOwnerBound("DTMAPI.Tests.ChordShortTap");
            owner.RegisterKeybind("toggle", "Ctrl+F6", DtmInputScope.Gameplay);
            var events = new List<string>();

            input.RecordFrame(
                InputAudienceSnapshot.Normal(DtmInputScope.Gameplay),
                new[] { new InputButtonSample("Control", true, true, false) },
                (dispatch, _) => { events.Add("pressed"); });
            input.ClearFrame();

            input.RecordFrame(
                InputAudienceSnapshot.Normal(DtmInputScope.Gameplay),
                new[]
                {
                    new InputButtonSample("Control", true, false, false),
                    new InputButtonSample("F6", false, true, true)
                },
                (dispatch, _) => { events.Add("pressed:" + dispatch.TriggerButton); });

            Assert(events.SequenceEqual(new[] { "pressed:F6" }), "A chord short tap should dispatch pressed even if the tapped key is already up.");
            Assert(owner.WasKeybindPressed("toggle"), "Chord short tap should expose pressed-this-frame.");
            Assert(!owner.IsKeybindDown("toggle"), "Chord short tap should not leave the aggregate keybind stuck down.");
        }

        private static void InputKeybindReleaseClearsHeldState()
        {
            var input = new InputService();
            IInputHelper owner = input.CreateOwnerBound("DTMAPI.Tests.ReleaseEdge");
            owner.RegisterKeybind("toggle", "F6", DtmInputScope.Gameplay);

            input.RecordFrame(
                InputAudienceSnapshot.Normal(DtmInputScope.Gameplay),
                new[] { new InputButtonSample("F6", true, true, false) },
                (_, _) => { });
            Assert(owner.IsKeybindDown("toggle"), "Pressed keybind should be tracked as down before release.");
            input.ClearFrame();

            input.RecordFrame(
                InputAudienceSnapshot.Normal(DtmInputScope.Gameplay),
                new[] { new InputButtonSample("F6", false, false, true) },
                (_, _) => { });

            Assert(!owner.IsKeybindDown("toggle"), "Released edge should clear held keybind state.");
        }

        private static void InputGenericModifiersMatchEitherPhysicalSide()
        {
            var input = new InputService();
            IInputHelper owner = input.CreateOwnerBound("DTMAPI.Tests.GenericModifier");
            owner.RegisterKeybind("toggle", "Ctrl+F6", DtmInputScope.Gameplay);
            int keybindPressed = 0;

            input.RecordFrame(
                InputAudienceSnapshot.Normal(DtmInputScope.Gameplay),
                new[]
                {
                    new InputButtonSample("RightControl", true, true, false),
                    new InputButtonSample("F6", true, true, false)
                },
                (dispatch, _) => { keybindPressed++; });

            Assert(keybindPressed == 1, "Generic Ctrl should match the right physical Control key.");
            Assert(DtmKeybindList.Parse("Ctrl+F6").Keybinds.Single().ContainsButton("LeftControl"), "Generic Ctrl should physically contain LeftControl.");
            Assert(DtmKeybindList.Parse("Ctrl+F6").Keybinds.Single().ContainsButton("RightControl"), "Generic Ctrl should physically contain RightControl.");
        }

        private static void InputOwnerBoundKeybindQueriesAreOwnerScoped()
        {
            var input = new InputService();
            IInputHelper ownerA = input.CreateOwnerBound("DTMAPI.Tests.OwnerScopedA");
            IInputHelper ownerB = input.CreateOwnerBound("DTMAPI.Tests.OwnerScopedB");
            ownerA.RegisterKeybind("toggle", "F6", DtmInputScope.Gameplay);
            ownerB.RegisterKeybind("toggle", "Y", DtmInputScope.Gameplay);

            input.RecordFrame(
                InputAudienceSnapshot.Normal(DtmInputScope.Gameplay),
                new[] { new InputButtonSample("F6", true, true, false) },
                (_, _) => { });

            Assert(ownerA.WasKeybindPressed("toggle"), "Owner A should see its own keybind state.");
            Assert(!ownerB.WasKeybindPressed("toggle"), "Owner B should not read Owner A's same-id keybind state.");
            Assert(ownerA.IsKeybindDown("toggle"), "Owner A should see its own held keybind.");
            Assert(!ownerB.IsKeybindDown("toggle"), "Owner B should not read Owner A's held keybind.");
            input.ClearFrame();

            input.RecordFrame(
                InputAudienceSnapshot.Normal(DtmInputScope.Gameplay),
                new[]
                {
                    new InputButtonSample("F6", false, false, true),
                    new InputButtonSample("Y", true, true, false)
                },
                (_, _) => { });

            Assert(!ownerA.WasKeybindPressed("toggle"), "Owner A should not read Owner B's same-id keybind state.");
            Assert(ownerB.WasKeybindPressed("toggle"), "Owner B should see its own keybind state.");
            Assert(!ownerA.IsKeybindDown("toggle"), "Owner A held state should clear after its release edge.");
            Assert(ownerB.IsKeybindDown("toggle"), "Owner B should see its own held keybind.");
        }

        private static void InputRegistrationUpdatePreservesUnchangedHeldState()
        {
            var input = new InputService();
            IInputHelper owner = input.CreateOwnerBound("DTMAPI.Tests.UpdateHeld");
            IInputRegistration registration = owner.RegisterKeybind("toggle", "F6", DtmInputScope.Gameplay);
            int keybindPressed = 0;

            input.RecordFrame(
                InputAudienceSnapshot.Normal(DtmInputScope.Gameplay),
                new[] { new InputButtonSample("F6", true, true, false) },
                (dispatch, _) => { keybindPressed++; });
            Assert(owner.IsKeybindDown("toggle"), "Initial held keybind should be tracked as down.");
            input.ClearFrame();

            registration.Update("F6", DtmInputScope.Gameplay);
            input.RecordFrame(
                InputAudienceSnapshot.Normal(DtmInputScope.Gameplay),
                new[] { new InputButtonSample("F6", true, false, false) },
                (dispatch, _) => { keybindPressed++; });

            Assert(keybindPressed == 1, "Unchanged registration update while held should not synthesize a second press.");
            Assert(owner.IsKeybindDown("toggle"), "Unchanged registration update should preserve held keybind state.");
        }

        private static void InputOwnerCleanupInvalidatesCachedButtons()
        {
            var input = new InputService();
            IInputHelper ownerA = input.CreateOwnerBound("DTMAPI.Tests.CacheA");
            IInputHelper ownerB = input.CreateOwnerBound("DTMAPI.Tests.CacheB");
            ownerA.RegisterKeybind("a", "F6", DtmInputScope.Gameplay);
            ownerB.RegisterKeybind("b", "Y", DtmInputScope.Gameplay);
            Assert(input.GetButtonsToSample(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay)).SequenceEqual(new[] { "F6", "Y" }), "Initial cached gameplay buttons should include both owners.");

            input.RemoveOwner("DTMAPI.Tests.CacheA");
            Assert(input.GetButtonsToSample(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay)).SequenceEqual(new[] { "Y" }), "Owner cleanup should invalidate cached sampled buttons.");

            ownerB.RegisterKeybind("plus", "Plus", DtmInputScope.Gameplay);
            Assert(input.GetButtonsToSample(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay)).SequenceEqual(new[] { "Equals", "Y" }), "Alias registration after cleanup should rebuild the cache with canonical buttons.");
        }

        private static void InputBlockedReleaseCleanupDoesNotDispatchOrStick()
        {
            var input = new InputService();
            input.CreateOwnerBound("DTMAPI.Tests.BlockedRelease").RegisterKeybind("test", "F10", DtmInputScope.Gameplay);

            input.RecordFrame(
                InputAudienceSnapshot.Normal(DtmInputScope.Gameplay),
                new[] { new InputButtonSample("F10", true, true, false) },
                (_, _) => { });
            Assert(input.IsDown("F10"), "Gameplay press should dispatch and set down-state.");
            input.ClearFrame();

            input.RecordFrame(
                new InputAudienceSnapshot(InputAudienceMode.PlatformModal, string.Empty, DtmInputScope.SaveLoaded, 0),
                new[] { new InputButtonSample("F10", false, false, true) },
                (_, _) => { });
            Assert(!input.IsDown("F10"), "Blocked release should clear down-state without dispatching gameplay input.");
        }

        private static void InputHelperSnapshotMethodsSupportKeybindLists()
        {
            var input = new InputService();
            IInputHelper owner = input.CreateOwnerBound("DTMAPI.Tests.HelperSnapshot");
            DtmKeybindList toggle = DtmKeybindList.Parse("Ctrl+F6");

            input.RecordFrame(
                InputAudienceSnapshot.Normal(DtmInputScope.Gameplay),
                new[]
                {
                    new InputButtonSample("LeftControl", true, true, false),
                    new InputButtonSample("F6", true, true, false)
                },
                (_, _) => { });

            Assert(toggle.IsDown(owner), "DtmKeybindList.IsDown(input) should match generic modifier aliases against physical side keys.");
            Assert(toggle.JustPressed(owner), "DtmKeybindList.JustPressed(input) should detect a pressed chord through the helper snapshot.");
            Assert(!toggle.JustReleased(owner), "Pressed chord should not report released in the same frame.");
            Assert(!DtmKeybindList.None.IsDown(owner) && !DtmKeybindList.None.JustPressed(owner) && !DtmKeybindList.None.JustReleased(owner), "None keybind lists should remain inert for helper-friendly methods.");

            input.ClearFrame();
            input.RecordFrame(
                InputAudienceSnapshot.Normal(DtmInputScope.Gameplay),
                new[]
                {
                    new InputButtonSample("LeftControl", true, false, false),
                    new InputButtonSample("F6", false, false, true)
                },
                (_, _) => { });

            Assert(!owner.IsDown(DtmButton.Parse("F6")) && owner.WasReleased(DtmButton.Parse("F6")), "IInputHelper.WasReleased(DtmButton) should expose typed release edges.");
            Assert(toggle.JustReleased(owner), "DtmKeybindList.JustReleased(input) should detect a chord release while the modifier is still down.");

            input.ClearTransientState();
            input.RecordFrame(
                InputAudienceSnapshot.Normal(DtmInputScope.Gameplay),
                new[]
                {
                    new InputButtonSample("RightShift", true, true, false),
                    new InputButtonSample("A", true, true, false)
                },
                (_, _) => { });
            Assert(DtmKeybindList.Parse("Shift+A").IsDown(owner), "Generic Shift aliases should match either physical shift key through helper-friendly keybind queries.");
        }

        private static void InputLocalSnapshotQueriesSampleNextFrameWithoutRegisteredRoots()
        {
            var input = new InputService();
            IInputHelper owner = input.CreateOwnerBound("DTMAPI.Tests.LocalSnapshot");
            DtmKeybindList toggle = DtmKeybindList.Parse("F6");

            Assert(input.GetButtonsToSample(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay)).Count == 0, "No local snapshot button should be sampled until a mod queries it.");

            Assert(!toggle.JustPressed(owner), "An unobserved local snapshot key should be false on the warm-up frame.");
            input.ClearFrame();
            Assert(input.GetButtonsToSample(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay)).SequenceEqual(new[] { "F6" }), "A helper query should request the key for the next input frame.");

            input.RecordFrame(
                InputAudienceSnapshot.Normal(DtmInputScope.Gameplay),
                new[] { new InputButtonSample("F6", true, true, false) },
                (_, _) => { });
            Assert(toggle.JustPressed(owner), "Local snapshot keybind helpers should consume sampled pressed edges without KeybindPressed registration.");

            int removed = input.RemoveOwner("DTMAPI.Tests.LocalSnapshot");
            Assert(removed == 1, "Owner cleanup should remove local snapshot button watches.");
            Assert(
                input.GetButtonsToSample(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay)).SequenceEqual(new[] { "F6" }),
                "Owner cleanup should remove the watch/root immediately while retaining a physically held button only until its release is sampled.");
            input.RecordFrame(
                InputAudienceSnapshot.Normal(DtmInputScope.Gameplay),
                new[] { new InputButtonSample("F6", false, false, true) },
                (_, _) => { });
            input.ClearFrame();
            Assert(
                input.GetButtonsToSample(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay)).Count == 0,
                "A released button with no owner watch, rearm requirement must leave the physical sample set.");
        }

        private static void InactiveOwnerBoundInputQueriesCannotRecreateLocalWatch()
        {
            const string ownerId = "DTMAPI.Tests.LocalSnapshot.Inactive";
            bool ownerActive = true;
            var input = new InputService();
            IInputHelper helper = input.CreateOwnerBound(ownerId, () =>
            {
                if (!ownerActive)
                    throw new InvalidOperationException("owner inactive");
            });
            DtmButton button = DtmButton.Parse("F6");

            helper.IsDown(button);


            Assert(input.RemoveOwner(ownerId) == 1, "Owner cleanup should remove the demand-local typed input watch.");
            ownerActive = false;
            AssertThrows(() => helper.IsDown(button), "A stale owner-bound input helper must reject typed state queries after deactivation.");
            AssertThrows(() => DtmKeybindList.Parse("F6").JustPressed(helper), "A stale owner-bound input helper must reject typed keybind-list queries after deactivation.");


            Assert(input.GetButtonsToSample(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay)).Count == 0, "Rejected stale typed input queries must not re-add a button to the sampled union.");
        }

        private static void InputLocalSnapshotWarmPathDoesNotAllocate()
        {
            var input = new InputService();
            IInputHelper owner = input.CreateOwnerBound("DTMAPI.Tests.LocalSnapshot.Allocation");
            DtmKeybindList toggle = DtmKeybindList.Parse("F6");
            var samples = new[] { new InputButtonSample("F6", false, false, false) };
            Action<InputKeybindDispatch, string> ignoreKeybindPressed = (_, _) => { };

            toggle.JustPressed(owner);
            input.ClearFrame();
            for (int index = 0; index < 256; index++)
            {
                Assert(input.GetButtonsToSample(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay)).Count == 1, "Warm local snapshot should keep exactly one sampled button.");
                input.RecordFrame(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay), samples, ignoreKeybindPressed);
                toggle.JustPressed(owner);
                input.ClearFrame();
            }

            IReadOnlyList<string> cachedBefore = input.GetButtonsToSample(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay));
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int index = 0; index < 10000; index++)
            {
                input.GetButtonsToSample(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay));
                input.RecordFrame(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay), samples, ignoreKeybindPressed);
                toggle.JustPressed(owner);
                input.ClearFrame();
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

            IReadOnlyList<string> cachedAfter = input.GetButtonsToSample(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay));
            Assert(allocated == 0, "Warm local snapshot polling should allocate zero bytes; allocated=" + allocated.ToString(CultureInfo.InvariantCulture) + ".");
            Assert(ReferenceEquals(cachedBefore, cachedAfter), "Stable local snapshot membership should preserve the cached sampled-button array instance.");

            input.ClearFrame();
            Assert(input.GetButtonsToSample(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay)).Count == 0, "A local snapshot watch not queried in the previous update should leave the active sample union.");
            input.ClearFrame();
            input.ClearFrame();

        }

        private static void InputRegisteredKeybindWarmPathDoesNotAllocate()
        {
            var input = new InputService();
            IInputHelper owner = input.CreateOwnerBound("DTMAPI.Tests.Registered.Allocation");
            owner.RegisterKeybind("toggle", "F6", DtmInputScope.Gameplay);
            var samples = new[] { new InputButtonSample("F6", false, false, false) };
            Action<InputKeybindDispatch, string> ignoreKeybindPressed = (_, _) => { };

            Assert(input.GetButtonsToSample(InputAudienceSnapshot.Normal(DtmInputScope.Title)).Count == 0, "A Gameplay-scoped registered hotkey must not be sampled on the title screen.");
            input.ClearFrame();
            for (int index = 0; index < 256; index++)
            {
                input.GetButtonsToSample(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay));
                input.RecordFrame(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay), samples, ignoreKeybindPressed);
                input.ClearFrame();
            }

            IReadOnlyList<string> cachedBefore = input.GetButtonsToSample(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay));
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int index = 0; index < 10000; index++)
            {
                input.GetButtonsToSample(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay));
                input.RecordFrame(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay), samples, ignoreKeybindPressed);
                input.ClearFrame();
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            IReadOnlyList<string> cachedAfter = input.GetButtonsToSample(InputAudienceSnapshot.Normal(DtmInputScope.Gameplay));
            Assert(allocated == 0, "Warm registered keybind polling should allocate zero Core bytes after caching the registration key and direct state evaluation; allocated=" + allocated.ToString(CultureInfo.InvariantCulture) + ".");
            Assert(ReferenceEquals(cachedBefore, cachedAfter), "Stable registered keybind membership should preserve the cached sampled-button array instance.");
        }

        private static void InputAudienceSnapshotRemainsImmutableForTheFrame()
        {
            var input = new InputService();
            IInputHelper owner = input.CreateOwnerBound("DTMAPI.Tests.Audience.Owner");
            owner.RegisterKeybind("F10", "F10");
            int pressed = 0;
            Action<InputKeybindDispatch, string> keyPress = (_, _) => pressed++;
            var normal = new InputAudienceSnapshot(InputAudienceMode.Normal, string.Empty, DtmInputScope.Gameplay, 1);
            var platform = new InputAudienceSnapshot(InputAudienceMode.PlatformModal, string.Empty, DtmInputScope.SaveLoaded, 2);
            Assert(input.GetButtonsToSample(normal).SequenceEqual(new[] { "F10" }), "Normal audience should sample its active registered button.");
            input.RecordFrame(
                platform,
                new[] { new InputButtonSample("F10", false, true, true) },
                keyPress);
            Assert(pressed == 1, "Opening a platform UI after sampling must not mutate the already-frozen normal audience.");

            input.ClearFrame();
            Assert(input.GetButtonsToSample(platform).SequenceEqual(new[] { "F10" }), "A platform-modal frame may keep a rearm button sampled without making it eligible for Mod input.");
            input.RecordFrame(
                normal,
                new[] { new InputButtonSample("F10", false, true, true) },
                keyPress);
            Assert(pressed == 1, "Closing the platform UI after sampling must take effect only on the next frame.");
        }

        private static void InputOwnerModalTargetsQueriesAndKeybindPress()
        {
            const string ownerAId = "DTMAPI.Tests.Modal.OwnerA";
            const string ownerBId = "DTMAPI.Tests.Modal.OwnerB";
            var input = new InputService();
            IInputHelper ownerA = input.CreateOwnerBound(ownerAId);
            IInputHelper ownerB = input.CreateOwnerBound(ownerBId);
            ownerA.RegisterKeybind("close", "Y", DtmInputScope.SaveLoaded);
            ownerB.RegisterKeybind("observe", "Y", DtmInputScope.SaveLoaded);

            int ownerAPressed = 0;
            Action<InputKeybindDispatch, string> keyPress = (binding, target) =>
            {
                Assert(binding.OwnerId == ownerAId && target == ownerAId, "Modal keybind should reach its owner.");
                ownerAPressed++;
            };

            var ownerModal = new InputAudienceSnapshot(InputAudienceMode.OwnerModal, ownerAId, DtmInputScope.SaveLoaded, 10);
            input.GetButtonsToSample(ownerModal);
            input.RecordFrame(
                ownerModal,
                new[] { new InputButtonSample("Y", true, true, false) },
                keyPress);
            Assert(ownerAPressed == 1 && ownerA.IsDown("Y") && ownerA.WasPressed("Y"), "Modal owner should receive and query its registered non-gameplay input.");
            Assert(!ownerB.IsDown("Y") && !ownerB.WasPressed("Y"), "A non-owner must see neutral state even when it registered the same button.");
            ownerB.Suppress("Y");
            Assert(ownerA.IsDown("Y"), "A non-owner Suppress call must be inert during an owner modal.");
            ownerA.Suppress("Y");
            Assert(!ownerA.IsDown("Y") && !ownerA.WasPressed("Y"), "The modal owner may suppress only its current-frame visible state.");

            input.ClearFrame();
            var normal = new InputAudienceSnapshot(InputAudienceMode.Normal, string.Empty, DtmInputScope.Gameplay, 11);
            input.GetButtonsToSample(normal);
            input.RecordFrame(
                normal,
                new[] { new InputButtonSample("Y", false, false, true) },
                keyPress);
        }

        private static void InputAudienceSteadyStateDoesNotAllocate()
        {
            const string ownerId = "DTMAPI.Tests.Audience.Allocation";
            var input = new InputService();
            input.CreateOwnerBound(ownerId).RegisterKeybind("toggle", "F6", DtmInputScope.SaveLoaded);
            var samples = new[] { new InputButtonSample("F6", false, false, false) };
            Action<InputKeybindDispatch, string> keyPress = (_, _) => { };
            var normal = new InputAudienceSnapshot(InputAudienceMode.Normal, string.Empty, DtmInputScope.Gameplay, 40);
            var modal = new InputAudienceSnapshot(InputAudienceMode.OwnerModal, ownerId, DtmInputScope.SaveLoaded, 41);

            for (int index = 0; index < 256; index++)
            {
                input.GetButtonsToSample(normal);
                input.RecordFrame(normal, samples, keyPress);
                input.ClearFrame();
            }
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long normalBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int index = 0; index < 10000; index++)
            {
                input.GetButtonsToSample(normal);
                input.RecordFrame(normal, samples, keyPress);
                input.ClearFrame();
            }
            long normalAllocated = GC.GetAllocatedBytesForCurrentThread() - normalBefore;
            Assert(normalAllocated == 0, "10,000 stable normal-audience frames should allocate zero Core bytes; allocated=" + normalAllocated.ToString(CultureInfo.InvariantCulture) + ".");

            for (int index = 0; index < 256; index++)
            {
                input.GetButtonsToSample(modal);
                input.RecordFrame(modal, samples, keyPress);
                input.ClearFrame();
            }
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long modalBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int index = 0; index < 10000; index++)
            {
                input.GetButtonsToSample(modal);
                input.RecordFrame(modal, samples, keyPress);
                input.ClearFrame();
            }
            long modalAllocated = GC.GetAllocatedBytesForCurrentThread() - modalBefore;
            Assert(modalAllocated == 0, "10,000 stable owner-modal frames should allocate zero Core bytes; allocated=" + modalAllocated.ToString(CultureInfo.InvariantCulture) + ".");
        }

        private static void Suppress_OneFrame_ClearsAfterUpdate()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string dir = NewTempGameDir();
                var runtime = new DtmApiRuntime(new FakeHost(dir), new ConfigMenuRegistry());
                IInputHelper input = GetInput(runtime);
                IEventsHelper events = CreateEventsProxy(runtime, "DTMAPI.Tests.Suppress");
                int pressed = 0;
                events.Input.KeybindPressed += (_, _) => pressed++;

                runtime.Start(string.Empty);
                runtime.UI.SetUiContext("Gameplay", canDrawOverlay: true, gameplayHotkeysAllowed: true, reason: "unit test");
                input.RegisterKeybind("F10", "F10");
                input.Suppress(" F10 ");
                runtime.RecordInputFrame(new[] { new InputButtonSample("F10", true, true, false) });
                runtime.RecordInputFrame(new[] { new InputButtonSample("F10", false, false, true) });
                Assert(pressed == 0, "Suppressed input should not dispatch DTMAPI input events during the current frame.");
                Assert(!input.WasPressed("F10"), "Suppressed input should not be reported as pressed.");
                Assert(!input.IsDown("F10"), "Suppressed input should not leave a down-state.");

                runtime.Update();
                Assert(!input.WasPressed("F10"), "Runtime update should clear one-frame pressed input state.");
                Assert(!input.IsDown("F10"), "Suppressed input should remain released after the frame clears.");

                runtime.RecordInputFrame(new[] { new InputButtonSample("F10", true, true, false) });
                Assert(pressed == 1 && input.WasPressed("F10") && input.IsDown("F10"), "Input should dispatch normally after one-frame suppression clears.");
                input.Suppress("F10");
                Assert(!input.WasPressed("F10") && !input.IsDown("F10"), "Suppressing after a press should clear helper pressed/down state even though the already-dispatched event cannot be undone.");
                runtime.RecordInputFrame(new[] { new InputButtonSample("F10", false, false, true) });
                runtime.Update();
                runtime.RecordInputFrame(new[] { new InputButtonSample("F10", true, true, false) });
                runtime.Input.ClearFrame();
                runtime.RecordInputFrame(new[] { new InputButtonSample("F10", false, false, true) });
                Assert(pressed == 2, "A new press should dispatch after suppression clears.");
                Assert(!input.IsDown("F10"), "Released input should clear the down-state.");
            }
            finally
            {
                RestorePersistentRoot(previousRoot);
            }
        }
    }
}
