package io.github.feignaine.fakecall;

import android.app.Activity;
import android.content.Intent;
import android.media.AudioAttributes;
import android.media.AudioFocusRequest;
import android.media.AudioFormat;
import android.media.AudioManager;
import android.media.AudioTrack;
import android.os.Bundle;

/** Test helper: takes the sound like a call in Discord or WhatsApp ("call", "call-transient") or like a video app ("video"). */
public class Main extends Activity {
    private AudioManager audio;
    private AudioFocusRequest focus;
    private AudioTrack track;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        audio = getSystemService(AudioManager.class);
        handle(getIntent());
    }

    @Override protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        handle(intent);
    }

    private void handle(Intent intent) {
        String what = intent.getStringExtra("do");
        stop();
        if (what == null || what.equals("end")) return;
        boolean call = what.startsWith("call");
        AudioAttributes attributes = new AudioAttributes.Builder()
            .setUsage(call ? AudioAttributes.USAGE_VOICE_COMMUNICATION : AudioAttributes.USAGE_MEDIA)
            .setContentType(call ? AudioAttributes.CONTENT_TYPE_SPEECH : AudioAttributes.CONTENT_TYPE_MOVIE).build();
        focus = new AudioFocusRequest.Builder(what.equals("call-transient") ? AudioManager.AUDIOFOCUS_GAIN_TRANSIENT : AudioManager.AUDIOFOCUS_GAIN)
            .setAudioAttributes(attributes).setOnAudioFocusChangeListener(change -> { }).build();
        audio.requestAudioFocus(focus);
        if (call) audio.setMode(AudioManager.MODE_IN_COMMUNICATION);
        // Silence on a loop: Android ends the call mode of an app that plays and records nothing.
        short[] silence = new short[16000];
        track = new AudioTrack.Builder().setAudioAttributes(attributes)
            .setAudioFormat(new AudioFormat.Builder().setSampleRate(16000).setEncoding(AudioFormat.ENCODING_PCM_16BIT)
                .setChannelMask(AudioFormat.CHANNEL_OUT_MONO).build())
            .setTransferMode(AudioTrack.MODE_STATIC).setBufferSizeInBytes(silence.length * 2).build();
        track.write(silence, 0, silence.length);
        track.setLoopPoints(0, silence.length, -1);
        track.play();
    }

    private void stop() {
        if (track != null) { track.stop(); track.release(); track = null; }
        if (focus != null) { audio.abandonAudioFocusRequest(focus); focus = null; }
        audio.setMode(AudioManager.MODE_NORMAL);
    }
}
