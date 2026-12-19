package com.clemtek.signin;

import android.app.Activity;
import android.os.Bundle;
import android.os.CancellationSignal;
import android.util.Log;

import androidx.credentials.ClearCredentialStateRequest;
import androidx.credentials.Credential;
import androidx.credentials.CredentialManager;
import androidx.credentials.CredentialManagerCallback;
import androidx.credentials.CredentialOption;
import androidx.credentials.CustomCredential;
import androidx.credentials.GetCredentialRequest;
import androidx.credentials.GetCredentialResponse;
import androidx.credentials.exceptions.ClearCredentialException;
import androidx.credentials.exceptions.GetCredentialCancellationException;
import androidx.credentials.exceptions.GetCredentialException;
import androidx.credentials.exceptions.GetCredentialInterruptedException;
import androidx.credentials.exceptions.GetCredentialProviderConfigurationException;
import androidx.credentials.exceptions.GetCredentialUnsupportedException;
import androidx.credentials.exceptions.NoCredentialException;

import com.google.android.libraries.identity.googleid.GetGoogleIdOption;
import com.google.android.libraries.identity.googleid.GetSignInWithGoogleOption;
import com.google.android.libraries.identity.googleid.GoogleIdTokenCredential;

/**
 * Google sign-in through Android's Credential Manager. Replaces the google-signin-unity plugin on Android, whose API
 * Google removed from play-services-auth 22 (2026-08).
 *
 * The C# side (GoogleCredentialManagerBridge) calls start() and polls state(), like the Sign in with Apple bridge, so
 * no Java callback has to reach into managed code. One request at a time: a new start() cancels the one before.
 */
public final class GoogleCredentialSignIn {
    private static final String TAG = "GoogleCredentialSignIn";

    public static final int IDLE = 0, WAITING = 1, SIGNED_IN = 2, FAILED = 3;

    private static int state = IDLE;
    private static int requestId;
    private static String idToken, email, errorKind, errorMessage;
    private static CancellationSignal cancel;

    private GoogleCredentialSignIn() {}

    /**
     * @param interactive true: the "Sign in with Google" dialog with every account (the player tapped the button).
     *                    false: only accounts that already signed in to this game, picked without a tap when there is
     *                    exactly one; otherwise Google shows its bottom sheet.
     */
    public static void start(final Activity activity, final String webClientId, final boolean interactive) {
        final int id;
        final CancellationSignal signal = new CancellationSignal();
        final CancellationSignal previous;
        synchronized (GoogleCredentialSignIn.class) {
            id = ++requestId;
            previous = cancel;
            cancel = signal;
            state = WAITING;
            idToken = email = errorKind = errorMessage = null;
        }
        if (previous != null) previous.cancel();

        activity.runOnUiThread(() -> {
            try {
                CredentialOption option = interactive
                        ? new GetSignInWithGoogleOption.Builder(webClientId).build()
                        : new GetGoogleIdOption.Builder()
                                .setServerClientId(webClientId)
                                .setFilterByAuthorizedAccounts(true)
                                .setAutoSelectEnabled(true)
                                .build();
                GetCredentialRequest request = new GetCredentialRequest.Builder().addCredentialOption(option).build();
                CredentialManager.create(activity).getCredentialAsync(activity, request, signal, Runnable::run,
                        new CredentialManagerCallback<GetCredentialResponse, GetCredentialException>() {
                            @Override public void onResult(GetCredentialResponse response) { succeed(id, response.getCredential()); }
                            @Override public void onError(GetCredentialException e) { fail(id, kindOf(e), e); }
                        });
            } catch (Throwable t) {
                fail(id, "unknown", t);
            }
        });
    }

    public static synchronized int state() { return state; }
    public static synchronized String idToken() { return idToken; }
    public static synchronized String email() { return email; }
    public static synchronized String errorKind() { return errorKind; }
    public static synchronized String errorMessage() { return errorMessage; }

    /** After an account deletion: Google must ask again instead of picking the same account by itself. */
    public static void clear(final Activity activity) {
        activity.runOnUiThread(() -> {
            try {
                CredentialManager.create(activity).clearCredentialStateAsync(new ClearCredentialStateRequest(), null,
                        Runnable::run, new CredentialManagerCallback<Void, ClearCredentialException>() {
                            @Override public void onResult(Void unused) { Log.i(TAG, "Credential state cleared."); }
                            @Override public void onError(ClearCredentialException e) { Log.w(TAG, "Clear failed: " + e); }
                        });
            } catch (Throwable t) {
                Log.w(TAG, "Clear failed: " + t);
            }
        });
    }

    private static void succeed(int id, Credential credential) {
        try {
            String type = credential.getType();
            if (!(credential instanceof CustomCredential)
                    || !(GoogleIdTokenCredential.TYPE_GOOGLE_ID_TOKEN_CREDENTIAL.equals(type)
                         || GoogleIdTokenCredential.TYPE_GOOGLE_ID_TOKEN_SIWG_CREDENTIAL.equals(type))) {
                fail(id, "unknown", new IllegalStateException("Unexpected credential type " + type));
                return;
            }
            Bundle data = credential.getData();
            GoogleIdTokenCredential google = GoogleIdTokenCredential.createFrom(data);
            synchronized (GoogleCredentialSignIn.class) {
                if (id != requestId) return;   // a newer request owns the result
                idToken = google.getIdToken();
                email = google.getId();        // the account's email address
                state = SIGNED_IN;
            }
        } catch (Throwable t) {
            fail(id, "unknown", t);
        }
    }

    private static void fail(int id, String kind, Throwable t) {
        Log.w(TAG, "Sign-in failed (" + kind + "): " + t);
        synchronized (GoogleCredentialSignIn.class) {
            if (id != requestId) return;
            errorKind = kind;
            errorMessage = t.getMessage();
            state = FAILED;
        }
    }

    private static String kindOf(GetCredentialException e) {
        if (e instanceof GetCredentialCancellationException) return "canceled";
        if (e instanceof NoCredentialException) return "none";
        if (e instanceof GetCredentialProviderConfigurationException) return "services";
        if (e instanceof GetCredentialUnsupportedException) return "services";
        if (e instanceof GetCredentialInterruptedException) return "interrupted";
        return "unknown";
    }
}
