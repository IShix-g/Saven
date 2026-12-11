# シリアライザ

セーブの保存形式は **Window → Saven → Settings → Serializer** で選びます。既定は JsonUtility で、追加パッケージを入れると他の形式も選べるようになります。

| 形式 | 追加パッケージ | 向いている用途 |
| --- | --- | --- |
| JsonUtility | 不要（既定） | まず試すとき。導入が簡単 |
| Newtonsoft.Json | `com.unity.nuget.newtonsoft-json` 3.0.2 以降 | Dictionary などを JSON で扱いたいとき |
| MemoryPack | `com.cysharp.memorypack` 1.22.0 以降 | 速度とサイズを重視するとき |
| MessagePack v3 | `com.github.messagepack-csharp` 3.1.12 以降 | サイズを重視するとき |

リリース後に形式を変えると、既存のセーブは読めなくなります。[Release モード](settings.md#release-モード)でロックしておくことをおすすめします。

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

Pixel 3a（Android 12、IL2CPP）で、所持品 10,000 件のデータを読み込んだときの中央値です。

| 形式 | サイズ | 読み込み時間 |
| --- | ---: | ---: |
| JsonUtility | 680 KB | 58 ms |
| Newtonsoft.Json | 680 KB | 147 ms |
| MemoryPack | 330 KB | 18 ms |
| MessagePack | 200 KB | 31 ms |

`InitializeAsync()` では、JsonUtility と Newtonsoft.Json の読み込みをワーカースレッドで行います。読み込み中もフレームが止まりにくくなります。

計測の条件と全データ：[デシリアライズの実機テスト](deserialization-performance.md) · [自動保存の実機テスト](autosave-performance.md)

## 導入方法

### JsonUtility

追加の作業はありません。保存するクラスに `[Serializable]` を付け、フィールドで値を持ちます。

### Newtonsoft.Json

`com.unity.nuget.newtonsoft-json` 3.0.2 以降がプロジェクトにあれば、**Serializer** で選べます。

### MemoryPack

1. UPM パッケージ `com.cysharp.memorypack` 1.22.0 以降と、対応する MemoryPack の NuGet パッケージを入れます。
2. **Serializer** で **MemoryPack** を選びます。

### MessagePack v3

1. UPM パッケージ `com.github.messagepack-csharp`（3.1.12 以降の 3.x）と、NuGet パッケージ `MessagePack`・`MessagePack.Annotations`・`MessagePackAnalyzer` を入れます。
2. **Serializer** で **MessagePack** を選びます。
3. IL2CPP 向けに、モデルへ属性を付けます。リリース後はキーの番号を変えないでください。

```csharp
[MessagePack.MessagePackObject]
public sealed partial class PlayerProgress
{
    [MessagePack.Key(0)]
    public int Level { get; set; }
}
```

## Editor だけ別の形式で保存する

**Editor Serializer Override** を設定すると、Editor では Player と別の形式・別のファイルで保存します。たとえば Player は MemoryPack、Editor は読みやすい JSON にできます。

- JSON 系を選ぶと **Editor Text Saves** が既定でオンになり、`<ファイル名>.editor.json` に整形済みの JSON を保存します。
- 暗号化を使うプロジェクトでも、Editor では暗号化しないファイルで確認できます。
- JSON 系の **Minify** をオンにすると、改行やインデントを省きます（既定は JsonUtility でオフ、Newtonsoft.Json でオン）。

## 独自のシリアライザ

`ISavenSerializer` を実装すると、独自の形式を使えます。

- JSON 形式なら `ISavenJsonSerializer` を実装すると、Editor のテキスト保存に対応します。
- 読み込みをワーカースレッドで実行しても安全な場合は、`ISavenWorkerDeserialization` も実装し、`PreferWorkerThreadForDeserialization` を `true` にします。
