# DeviceSaveProtector resolves the class, method and result fields through Unity's JNI bridge.
-keep class com.ishix.saven.SaveCrypto {
    public static com.ishix.saven.SaveCrypto$Result transform(java.lang.String, byte[], boolean);
}

-keep class com.ishix.saven.SaveCrypto$Result {
    public int status;
    public byte[] data;
}
