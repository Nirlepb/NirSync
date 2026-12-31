(() => {
  // Detect visitor OS for the hero CTA button
  const btn = document.getElementById("primaryDownloadBtn");
  const ua = navigator.userAgent.toLowerCase();
  if (btn) {
    if (ua.includes("mac")) {
      btn.textContent = "Download for macOS";
      btn.href = "#downloads";
    } else if (ua.includes("linux")) {
      btn.textContent = "Download for Linux";
      btn.href = "#downloads";
    } else {
      btn.textContent = "Download for Windows (v0.7.0)";
      btn.href = "https://github.com/Nirlepb/NirSync/releases/latest";
    }
  }

  // Interactive Web Audio sync delay simulator
  const slider = document.getElementById("simSlider");
  const valEl = document.getElementById("simOffsetVal");
  const statusEl = document.getElementById("simStatus");
  const pulseA = document.getElementById("pulseA");
  const pulseB = document.getElementById("pulseB");
  const playBtn = document.getElementById("playPulseBtn");
  const randBtn = document.getElementById("randomSkewBtn");
  const resetBtn = document.getElementById("resetSimBtn");

  let audioCtx = null;
  const ensureAudio = () => {
    if (!audioCtx) audioCtx = new (window.AudioContext || window.webkitAudioContext)();
    if (audioCtx.state === "suspended") audioCtx.resume();
    return audioCtx;
  };

  const updateReadout = () => {
    const v = Number(slider.value);
    valEl.textContent = v > 0 ? `+${v}` : `${v}`;
    if (Math.abs(v) === 0) {
      statusEl.textContent = "Both earpieces hit as one crisp sound (in sync!)";
    } else if (v > 0) {
      statusEl.textContent = `Earpiece A plays ${v} ms later (catching B up)`;
    } else {
      statusEl.textContent = `Earpiece B plays ${Math.abs(v)} ms later (catching A up)`;
    }
  };

  const triggerDot = (el) => {
    el.classList.remove("pulse-active");
    void el.offsetWidth;
    el.classList.add("pulse-active");
  };

  const beep = (ctx, freq, startOffsetSec) => {
    const osc = ctx.createOscillator();
    const gain = ctx.createGain();
    const t = ctx.currentTime + startOffsetSec;
    osc.type = "sine";
    osc.frequency.setValueAtTime(freq, t);
    gain.gain.setValueAtTime(0.0001, t);
    gain.gain.exponentialRampToValueAtTime(0.22, t + 0.008);
    gain.gain.exponentialRampToValueAtTime(0.0001, t + 0.11);
    osc.connect(gain);
    gain.connect(ctx.destination);
    osc.start(t);
    osc.stop(t + 0.12);
  };

  const playPulse = () => {
    const ctx = ensureAudio();
    const offsetMs = Number(slider.value);
    const delayA = offsetMs > 0 ? offsetMs : 0;
    const delayB = offsetMs < 0 ? Math.abs(offsetMs) : 0;

    beep(ctx, 523.25, delayA / 1000);
    beep(ctx, 659.25, delayB / 1000);

    setTimeout(() => triggerDot(pulseA), delayA);
    setTimeout(() => triggerDot(pulseB), delayB);
  };

  slider?.addEventListener("input", updateReadout);
  playBtn?.addEventListener("click", playPulse);
  randBtn?.addEventListener("click", () => {
    const choices = [-85, -55, -35, 40, 65, 95];
    slider.value = choices[Math.floor(Math.random() * choices.length)];
    updateReadout();
    playPulse();
  });
  resetBtn?.addEventListener("click", () => {
    slider.value = 0;
    updateReadout();
    playPulse();
  });

  document.querySelectorAll(".nudge-btn").forEach((b) => {
    b.addEventListener("click", () => {
      const d = Number(b.dataset.delta);
      slider.value = Math.max(-120, Math.min(120, Number(slider.value) + d));
      updateReadout();
      playPulse();
    });
  });

  updateReadout();
})();
