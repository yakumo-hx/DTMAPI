using System;
using System.Linq;
using DTMAPI.AudioContent;

namespace DTMAPI.Modules.Audio
{
    internal sealed partial class AudioEngine
    {
        internal Func<Action<SoundEndReceipt>, Action, MusicStart>? CaptureMusicEvent(string logical, out string owner)
        {
            var selected = registrations.Where(b => !b.Closed)
                .SelectMany((b, registration) => b.Input.Events.Select((e, i) => new { Batch = b, Definition = e, Index = i, Registration = registration }))
                .Where(e => e.Definition.NativeEvent.Length != 0 && string.Equals(e.Definition.NativeEvent, logical, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(e => e.Batch.Order).ThenByDescending(e => e.Registration).ThenByDescending(e => e.Index).FirstOrDefault();
            owner = selected?.Batch.Owner ?? "";
            return selected == null ? null : CaptureMusic(selected.Batch, selected.Definition.Key);
        }
        private Func<Action<SoundEndReceipt>, Action, MusicStart> CaptureMusic(Batch batch, string eventKey)
        {
            // Bind once to this exact immutable registration, never resolve a
            // future registration with the same public key from a late job.
            return (ended, invalidate) =>
            {
                try
                {
                    if (batch.Closed || retiringWorld) return new MusicStart(null, true);
                    batch.Guard();
                    if (batch.State == AudioPreparationState.Failed || batch.State == AudioPreparationState.CleanupPending)
                        return new MusicStart(null, true);
                    if (batch.State != AudioPreparationState.Ready) return new MusicStart(null, false);
                    var evt = batch.Events[eventKey];
                    if (evt.Media.Streaming && !ReadyStreaming(batch, evt, out _))
                        return new MusicStart(null, evt.Media.StreamState == AudioPreparationState.Failed);
                    var voice = TryStartVoice(batch, batch.Events[eventKey], 0, null, ended, invalidate);
                    return new MusicStart(voice, voice == null);
                }
                catch (Exception ex)
                {
                    warnOnce("music:" + batch.Owner + ":" + eventKey, $"播放 {batch.Owner} 的音乐事件 {eventKey} 失败：{ex}");
                    return new MusicStart(null, true);
                }
            };
        }
    }
    internal readonly struct MusicStart
    {
        internal readonly OwnedSoundBank.Voice? Voice;
        internal readonly bool Failed;
        internal MusicStart(OwnedSoundBank.Voice? voice, bool failed) { Voice = voice; Failed = failed; }
    }
}
