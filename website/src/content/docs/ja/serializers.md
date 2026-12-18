---
title: "シリアライザ"
---

セーブの保存形式は **Window → Saven → Settings → Serializer** で選びます。追加パッケージを入れると他の形式も選べるようになります。

既定の JsonUtility は、追加パッケージなしですぐ試せるため既定になっていますが、推奨ではありません。プロパティや `Dictionary` を保存できず、データが大きいと保存・読み込みで処理落ちしやすくなります。リリース前に、[保存できる値](#保存できる値) と [速度とサイズ](#速度とサイズ) を確認して形式を選んでください。

| 形式 | 追加パッケージ | 向いている用途 |
| --- | --- | --- |
| JsonUtility | 不要（既定） | まず試すとき。導入が簡単 |
| Newtonsoft.Json | `com.unity.nuget.newtonsoft-json` 3.0.2 以降 | Dictionary などを JSON で扱いたいとき |
| [MemoryPack](https://github.com/Cysharp/MemoryPack) | `com.cysharp.memorypack` 1.22.0 以降 | 速度とサイズを重視するとき |
| [MessagePack v3](https://github.com/MessagePack-CSharp/MessagePack-CSharp) | `com.github.messagepack-csharp` 3.1.12 以降 | サイズを重視するとき |

リリース後に形式を変えると、既存のセーブは読めなくなります。[Release モード](../settings/#release-モード)でロックしておくことをおすすめします。

## 保存と読み込みを試す

1. [導入方法](#導入方法) に沿ってパッケージを追加し、[設定画面](../settings/#設定画面) の **Serialization → Serializer** で形式を選びます。
2. 下の表に合わせてモデルの属性やフィールドを設定します。モデルの例は [MemoryPack](#memorypack) と [MessagePack v3](#messagepack-v3) にあります。
3. 新しいファイル名で [保存と再読み込み](../#クイックスタート) を試します。ビルドしたアプリ（Player）と同じ形式を Editor で試すには **Editor Serializer Override** を **None** にします。

## 保存できる値

どの型やメンバーを保存できるかは、選んだシリアライザによって決まります。Saven が独自に制限を加えることはありません。

| 形式 | 保存されるメンバー | 主な注意点 |
| --- | --- | --- |
| JsonUtility | `public` フィールドと `[SerializeField]` を付けたフィールド | プロパティ・`Dictionary`・多次元配列は保存されません。入れ子のクラスにも `[Serializable]` が必要です |
| Newtonsoft.Json | `public` フィールドとプロパティ | `Dictionary` も保存できます |
| MemoryPack | モデルに `[MemoryPackable]` を付け、`partial` にします | 入れ子の独自クラスにも `[MemoryPackable]` が必要です |
| MessagePack v3 | `[Key]` を付けたメンバー | モデルに `[MessagePackObject]` を付けます |

保存されないメンバーがあっても、エラーにはならないことがあります。値が戻らないときは、まず使っているシリアライザの仕様を確認してください。詳しくは各ライブラリのドキュメントを参照してください。

## 速度とサイズ

データが少ない場合や、すでに JSON で保存しているプロジェクトに導入する場合は、JSON 系のままで構いません。セーブが大きくなりそうな場合や、保存時のカクつきをできるだけ抑えたい場合は、高速な**MemoryPack**をおすすめします。

Pixel 3a（Android 12、IL2CPP）で、所持品 10,000 件のデータを扱ったときの中央値です。

| 形式 | サイズ | 読み込み時間 | 保存で止まる時間 |
| --- | ---: | ---: | ---: |
| JsonUtility | 680 KB | 58 ms | 56 ms |
| Newtonsoft.Json | 680 KB | 147 ms | 90 ms |
| MemoryPack | 330 KB | 18 ms | 10 ms |
| MessagePack v3 | 200 KB | 31 ms | 15 ms |

保存で止まる時間は、自動セーブの呼び出しからゲームに戻るまでの時間です（書き込みはワーカースレッドで行うため、主にシリアライズの時間）。30 fps の1フレームは約33 ms なので、JSON 系ではこの規模のセーブで保存時にフレームが落ちます。

JsonUtility と Newtonsoft.Json は、`InitializeAsync()` でワーカースレッドでの変換が可能です。**Allow Worker Deserialization** がオフの場合やスキーマ移行を登録したモデルでは、メインスレッドで変換します。`Initialize()` との違いと使い分けは [どちらを使うか](../getting-started/#どちらを使うか) を参照してください。

計測の条件と全データ：[デシリアライズの実機テスト](../deserialization-performance/) · [自動保存の実機テスト](../autosave-performance/)

## 導入方法

インストール手順、対応バージョン、利用上の注意は各ライブラリの公式ドキュメントで確認してください。Saven 側で必要な作業は、パッケージを入れた後に **Serializer** で形式を選ぶことだけです。

### JsonUtility

追加の作業はありません。保存するクラスに `[Serializable]` を付け、フィールドで値を持ちます。

→ [JSON Serialization（Unity マニュアル）](https://docs.unity3d.com/Manual/json-serialization.html)

### Newtonsoft.Json

`com.unity.nuget.newtonsoft-json` 3.0.2 以降がプロジェクトにあれば、**Serializer** で選べます。

→ [Newtonsoft Json Unity Package](https://docs.unity3d.com/Packages/com.unity.nuget.newtonsoft-json@3.2/manual/index.html)

### MemoryPack

1. UPM パッケージ `com.cysharp.memorypack` 1.22.0 以降と、対応する MemoryPack の NuGet パッケージを入れます。
2. **Serializer** で **MemoryPack** を選びます。
3. モデルに `[MemoryPackable]` を付け、`partial` にします。次の例でクイックスタートの `PlayerProgress` を置き換えられます。`[System.Serializable]` は Editor で JsonUtility も使うために付けています。

```csharp
[System.Serializable]
[MemoryPack.MemoryPackable]
public sealed partial class PlayerProgress
{
    public int Level = 1;
}
```

→ [MemoryPack の Unity での導入方法](https://github.com/Cysharp/MemoryPack#unity)

### MessagePack v3

1. UPM パッケージ `com.github.messagepack-csharp`（3.1.12 以降の 3.x）と、NuGet パッケージ `MessagePack`・`MessagePack.Annotations`・`MessagePackAnalyzer` を入れます。
2. **Serializer** で **MessagePack** を選びます。
3. IL2CPP 向けに、モデルへ属性を付けます。リリース後はキーの番号を変えないでください。

```csharp
[System.Serializable]
[MessagePack.MessagePackObject]
public sealed partial class PlayerProgress
{
    [MessagePack.Key(0)]
    public int Level = 1;
}
```

→ [MessagePack for C# の Unity での導入方法](https://github.com/MessagePack-CSharp/MessagePack-CSharp#unity)

## Editor だけ別の形式で保存する

**Editor Serializer Override** を設定すると、Editor ではビルドしたアプリと別の形式・別のファイルで保存します。たとえば、ビルドしたアプリでは MemoryPack、Editor では読みやすい JSON にできます。

- JSON 系を選ぶと **Editor Text Saves** が既定でオンになり、`<ファイル名>.editor.json` に整形済みの JSON を保存します。
- 暗号化を使うプロジェクトでも、Editor では[暗号化しないファイル](../encryption/#editor-で確認する)で確認できます。
- JSON 系の **Minify** をオンにすると、改行やインデントを省きます（既定は JsonUtility でオフ、Newtonsoft.Json でオン）。

## 独自のシリアライザ

`ISavenSerializer` の実装を、ビルドに含まれるアセンブリ（Editor 専用ではないアセンブリ）に置き、コンパイル後に **Serializer** で選びます。候補に出すには、`[Serializable]` を付け、引数なしの public コンストラクターを持つ具象クラスにします。`MonoBehaviour` や `ScriptableObject` は使えません。

次の例は、文字列を UTF-8 に変換する部分と独自の形式 ID を指定する場所を示しています。通常の JSON 保存には組み込みの JsonUtility が使えます。

```csharp
[System.Serializable]
public sealed class ExampleSerializer : Saven.ISavenSerializer
{
    public string FormatId => "example-json-v1";

    public byte[] Serialize<T>(T value)
        => System.Text.Encoding.UTF8.GetBytes(UnityEngine.JsonUtility.ToJson(value));

    public T Deserialize<T>(byte[] data)
        => UnityEngine.JsonUtility.FromJson<T>(System.Text.Encoding.UTF8.GetString(data));
}
```

`FormatId` は他の形式と区別できる 1〜255 バイトの UTF-8 文字列です。空白だけの値は使えません。保存済みのファイルと設定の ID が一致しないと読み込めません。

- JSON 形式なら `ISavenJsonSerializer` を実装すると、Editor のテキスト保存に対応します。
- 読み込みをワーカースレッドで実行しても安全な場合は、`ISavenWorkerDeserialization` も実装し、`PreferWorkerThreadForDeserialization` を `true` にします。
