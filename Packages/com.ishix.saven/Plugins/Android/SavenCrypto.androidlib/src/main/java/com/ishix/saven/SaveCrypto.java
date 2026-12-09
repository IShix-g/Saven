package com.ishix.saven;

import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import java.nio.charset.StandardCharsets;
import java.security.KeyStore;
import java.util.Arrays;
import javax.crypto.AEADBadTagException;
import javax.crypto.Cipher;
import javax.crypto.KeyGenerator;
import javax.crypto.SecretKey;
import javax.crypto.spec.GCMParameterSpec;

public final class SaveCrypto {
    private static final String KEYSTORE = "AndroidKeyStore";
    private static final int NONCE_SIZE = 12;
    private static final int TAG_SIZE = 16;
    private static final byte[] CONTEXT = "IShix.Saven/AES-GCM/v2".getBytes(StandardCharsets.UTF_8);

    private SaveCrypto() {}

    public static final class Result {
        public final int status;
        public final byte[] data;

        Result(int status, byte[] data) {
            this.status = status;
            this.data = data;
        }
    }

    public static synchronized Result transform(String alias, byte[] input, boolean encrypt) {
        try {
            KeyStore store = KeyStore.getInstance(KEYSTORE);
            store.load(null);
            SecretKey key = (SecretKey) store.getKey(alias, null);
            if (key == null) {
                if (!encrypt)
                    return new Result(2, null);

                KeyGenerator generator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, KEYSTORE);
                generator.init(new KeyGenParameterSpec.Builder(alias,
                    KeyProperties.PURPOSE_ENCRYPT | KeyProperties.PURPOSE_DECRYPT)
                    .setKeySize(256)
                    .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                    .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                    .build());
                key = generator.generateKey();
            }

            Cipher cipher = Cipher.getInstance("AES/GCM/NoPadding");
            if (encrypt) {
                cipher.init(Cipher.ENCRYPT_MODE, key);
                cipher.updateAAD(CONTEXT);
                byte[] nonce = cipher.getIV();
                if (nonce.length != NONCE_SIZE)
                    return new Result(3, null);

                byte[] ciphertext = cipher.doFinal(input);
                byte[] combined = Arrays.copyOf(nonce, nonce.length + ciphertext.length);
                System.arraycopy(ciphertext, 0, combined, nonce.length, ciphertext.length);
                return new Result(0, combined);
            }

            if (input.length < NONCE_SIZE + TAG_SIZE)
                return new Result(1, null);
            cipher.init(Cipher.DECRYPT_MODE, key, new GCMParameterSpec(TAG_SIZE * 8, input, 0, NONCE_SIZE));
            cipher.updateAAD(CONTEXT);
            return new Result(0, cipher.doFinal(input, NONCE_SIZE, input.length - NONCE_SIZE));
        } catch (AEADBadTagException error) {
            return new Result(1, null);
        } catch (Exception error) {
            return new Result(3, null);
        }
    }
}
