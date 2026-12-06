using CCL.Types.Proxies.Audio;
using UnityEngine;

namespace CCL.Types.Proxies.Indicators
{
    [AddComponentMenu("CCL/Proxies/Indicators/Lamp Control Proxy")]
    public class LampControlProxy : MonoBehaviour, ISelfValidation
    {
        public enum LampState
        {
            Off,
            On,
            Blinking,
            None
        }

        public IndicatorEmissionProxy lampInd = null!;
        public LampState lampState;
        public AudioClip warningAudio = null!;
        public AudioClip onStateBuzzingLoopAudio = null!;
        public AudioClip blinkStateBuzzingLoopAudio = null!;
        public DVAudioMixerGroup audioMixerGroup = DVAudioMixerGroup.Cab;

        public SelfValidationResult Validate(out string message, out string? highlight)
        {
            if (lampInd == null)
            {
                return this.FailForNull(nameof(lampInd), out message, out highlight);
            }

            return this.Pass(out message, out highlight);
        }
    }
}
