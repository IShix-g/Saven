---
title: "セーブデータの保存場所はどこ？OS別に解説"
description: "Unity の Application.persistentDataPath を Windows、macOS、iOS、Android で確認する方法。Android の内部・外部ストレージ、Write Permission と Storage Location の違い、アップデートで保存先が変わる事故の防ぎ方を解説します。"
---

Unity でファイルを保存するときによく使うフォルダーは `Application.persistentDataPath` で確認できます。[OS 別の保存場所一覧](#2-os-別の保存場所一覧)から、お使いの環境を探してみてください。

このサイトで紹介しているセーブ管理ライブラリ Saven は、既定でその中の `Saven` フォルダーに保存します。[ファイル名や Editor での確認方法](#8-saven-のセーブファイルはどこにある)も紹介します。

公開済みのゲームでは、保存先の設定を変えると以前のセーブが見つからなくなることがあります。まずは設定を変えずに、実際のパスを確認しましょう。

## 1. 保存場所を調べるには

Unity でゲームの進行をファイルに保存するとき、よく使われるのが `Application.persistentDataPath` です。次のスクリプトをシーン内の有効な GameObject に追加して実行すると、フォルダーの場所をログに出せます。

```csharp
using UnityEngine;

public sealed class SaveLocationCheck : MonoBehaviour
{
    void Start()
    {
        Debug.Log($"persistentDataPath = {Application.persistentDataPath}");
    }
}
```

Editor で Play すると開発用 PC のパスが出ます。スマートフォンの保存先を知りたいときは、**対象の端末でビルドを実行し、端末側のログを確認してください。** Android なら Android Studio の Logcat で `persistentDataPath` を検索できます。

ここでわかるのは、ファイルを置くためのフォルダーです。実際のファイル名やサブフォルダーは保存処理で決まります。例えば次のコードなら、ログに出たパスの下にある `Saves` フォルダーの `progress.json` を探します。

```csharp
var path = System.IO.Path.Combine(
    Application.persistentDataPath, "Saves", "progress.json");
```

`PlayerPrefs.SetInt()` などで保存した値は探す場所が違います。例えば Windows ではレジストリ、Android では SharedPreferences が使われます。[Unity の PlayerPrefs リファレンス](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/PlayerPrefs.html)

## 2. OS 別の保存場所一覧

[Unity の persistentDataPath リファレンス](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Application-persistentDataPath.html)に基づく代表例です。山かっこの部分はプロジェクトや端末ごとに変わります。

| 実行環境 | 保存先の例 |
| --- | --- |
| Windows（Editor・通常の PC ビルド） | `%USERPROFILE%\AppData\LocalLow\<CompanyName>\<ProductName>` |
| macOS | `~/Library/Application Support/unity.<CompanyName>.<ProductName>` |
| iOS | `/var/mobile/Containers/Data/Application/<GUID>/Documents` |
| Android（外部ストレージのアプリ専用領域） | `/storage/emulated/<ユーザーID>/Android/data/<パッケージ名>/files` |
| Android（内部ストレージのアプリ専用領域） | `/data/user/0/<パッケージ名>/files` など |

パスは端末や設定によって変わります。表の文字列をコードに書き込むと、手元の端末でしか読み込めないことがあります。保存時も読み込み時も、そのときの `Application.persistentDataPath` からパスを組み立ててください。

## 3. Windows と macOS でフォルダーを開く

### Windows

**保存先の例**

```text
%USERPROFILE%\AppData\LocalLow\<CompanyName>\<ProductName>
```

エクスプローラーのアドレスバーに `%USERPROFILE%\AppData\LocalLow` を貼り付けて Enter を押します。Unity の **Edit → Project Settings → Player** にある **Company Name**、**Product Name** の順にフォルダーを開きます。

`%APPDATA%` で開くのは通常 `Roaming` です。そこに会社名が見つからなければ、まず `LocalLow` を開いているか確認しましょう。

### macOS

**保存先の例**

```text
~/Library/Application Support/unity.<CompanyName>.<ProductName>
```

Finder で **Shift + Command + G** を押し、`~/Library/Application Support/` を入力します。その中の `unity.<会社名>.<製品名>` フォルダーを開きます。

## 4. iOS でセーブファイルを確認する

**保存先の例**

```text
/var/mobile/Containers/Data/Application/<GUID>/Documents
```

iOS ではアプリごとにデータを置く領域が分かれています。表にある `<GUID>` の部分は変わることがあるので、フルパスをセーブデータに記録せず、起動のたびに `Application.persistentDataPath` から組み立てます。

開発用の実機を Mac に接続し、Xcode で対象アプリのデータコンテナを取得できる場合は、次の場所を確認します。

- **Window → Devices and Simulators** から **Download Container** で `.xcappdata` を取得した場合は、Finder で右クリックし、**パッケージの内容を表示** から `AppData/Documents` を開きます。
- [Xcode 27 の Device Hub](https://developer.apple.com/documentation/xcode-release-notes/xcode-27-release-notes) でバンドル ID の名前のフォルダーを取得した場合は、その中の `Documents` を確認します。

## 5. Android の保存場所がわかりにくい理由

**保存先の例（外部ストレージのアプリ専用領域）**

```text
/storage/emulated/0/Android/data/<パッケージ名>/files
```

**保存先の例（内部ストレージのアプリ専用領域）**

```text
/data/user/0/<パッケージ名>/files
```

SD カードがない端末でも、設定によってどちらかが使われます。

### SD カードがないのに、なぜ外部ストレージ？

Android の「外部ストレージ」には、端末本体のストレージを使って外部ストレージとして見せている領域も含まれます。SD カードのないスマートフォンで `/storage/emulated/0/` が使われるのはそのためです。

もう一つのポイントは、外部ストレージの中にも、そのゲーム専用の場所があることです。

```text
Android 端末（ユーザー ID が 0 の例）
├─ 内部ストレージ
│  └─ アプリ専用  /data/user/0/com.example.game/files/
└─ 外部ストレージ（端末本体にある場合もある）
   ├─ アプリ専用  /storage/emulated/0/Android/data/com.example.game/files/
   └─ 共有領域    /storage/emulated/0/Download/ など
```

| 領域 | Android での取得方法の例 | どんなときに使う？ |
| --- | --- | --- |
| 内部のアプリ専用領域 | `getFilesDir()` | 外部ストレージが使えないときも必要なゲームの進行 |
| 外部のアプリ専用領域 | `getExternalFilesDir(null)` | そのアプリだけで使うファイル。取り外せる媒体なら利用できなくなる場合がある |
| 共有領域 | システムのファイル選択画面など | プレイヤーが保存先を選ぶエクスポート用ファイルなど |

内部・外部のどちらでも、アプリ専用領域のファイルはアンインストール時に削除されます。外部に置いたセーブも、再インストール後に使えるバックアップとしては頼れません。[Android のアプリ専用ストレージ](https://developer.android.com/training/data-storage/app-specific?hl=ja)

### ゲームでは読めるのにファイル管理アプリから見えない

Android 4.4（API 19）以降、外部ストレージにあるアプリ専用のフォルダーは、ストレージ権限なしで読み書きできます。一方、Android 11 以降では、ファイル管理アプリなどから `Android/data/` 以下を開くことが制限されています。[Android のファイル選択に関する制限](https://developer.android.com/training/data-storage/shared/documents-files?hl=ja)

つまり、ファイル管理アプリでフォルダーを選べなくても、ゲームは正常にセーブできている場合があります。権限を増やす前に、開発用ビルドで次の順に確認しましょう。

1. 保存処理に渡したファイルのフルパスを Logcat で確認する。
2. 書き込みの成功を確認し、ゲームを起動し直す。
3. 読み込み時のフルパスが保存時と一致し、保存した値が戻るか確認する。

開発用のデバッグ可能なアプリなら、Android Studio の [Device Explorer](https://developer.android.com/studio/debug/device-file-explorer?hl=ja) も使えます。内部領域を調べるときは `data/data/<パッケージ名>/files` を確認します。通常の製品版では、アプリの内部領域を自由に参照できません。

### Unity の設定で何が変わる？

**Edit → Project Settings → Player** で Android を選び、**Other Settings** を開きます。似た選択肢が並ぶので、何を変更したいのかで項目を選びます。

| 設定 | 決めること |
| --- | --- |
| Install Location | アプリ本体のインストール先の希望 |
| Write Permission | 外部ストレージへの書き込み権限を要求する設定 |
| Storage Location（Data Location と表示される場合もあります） | アプリのデータを内部・外部のどちらに置くか |

Unity 6.0 の [persistentDataPath の説明](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Application-persistentDataPath.html)では、Android の一般的な保存先として `getExternalFilesDir` が紹介されています。[Unity 6.3 の Android Player 設定](https://docs.unity.com/en-us/engine/6000.3/manual/platform-specific/android/getting-started/class-player-settings)では、Storage Location に次の選択肢があります。

- **Prefer External** は外部ストレージを優先し、利用できない場合は内部ストレージを使います。
- **Force Internal** は内部ストレージを使います。外部ストレージがゲーム中に取り外されても必要なデータを扱う場合に向いています。

**Write Permission が Internal でも、Storage Location が Prefer External なら、保存先が外部のアプリ専用領域になることがあります。** 逆に Write Permission を External (SDCard) に変えても、今あるセーブファイルが外部へ移動するわけではありません。

## 6. アップデートで保存先が変わるとどうなる？

例えば、バージョン 1.0 でレベル 35 まで進めたプレイヤーがいるとします。バージョン 1.1 の開発中に Prefer External から Force Internal へ変更し、端末上で実際に保存先が切り替わったら、何が起きるでしょうか。

```text
1.0 が保存した場所（外部）
/storage/emulated/0/Android/data/com.example.game/files/Saven/progress.dat
└─ レベル 35

1.1 が探した場所（内部）
/data/user/0/com.example.game/files/Saven/progress.dat
└─ ファイルが見つからない
```

古いファイルが残っていても、新しい場所だけを探すゲームには初回起動と同じように見えます。ここでレベル 1 を保存すると、同じファイル名で進行の異なるセーブが 2 つできます。

### 公開前に上書きアップデートで試す

1. テスト端末に公開中のバージョンを入れ、レベル 35、コイン 12,800 枚など、初期値と区別できる状態で保存します。再起動して値が戻ることを確かめます。
2. **アンインストールやデータ消去をせずに**、同じパッケージ名で署名に互換性のある新しいビルドへ更新します。
3. 新しいビルドの初回起動で、初期値を自動保存する前に読み込み先と進行を確認します。値が戻らなければ、旧版と新版の保存先、サブフォルダー名、ファイル名を順番に比べます。
4. レベル 35 が戻ったらコインを 1 枚増やして保存し、再起動して 12,801 枚になることを確認します。移行のたびに旧データで上書きしてしまう不具合も、この手順で見つけられます。

意図しない変更なら公開前に設定を戻します。保存先を変える必要があるなら、旧ファイルを読み、新しい場所に保存し、読み直して内容を確認するところまで移行処理に含めます。旧ファイルを読めなかったときは初期値の保存を保留し、再試行できるようにします。

## 7. Saven で Android の設定ミスを防ぐ

Unity の **Window → Saven → Settings** には、権限と保存先を別々にチェックする仕組みがあります。

### 不要な外部書き込み権限を検出する

Saven でセーブするために Write Permission を External (SDCard) にする必要はありません。ほかの機能で必要なければ **Internal** にし、Saven の **Android Write Permission → Build Policy** を **Error** にしておくと、あとで External に変わったときに気づけます。

<details>
<summary>Build Policy の選択肢と、導入時に選ばれる値</summary>

| Build Policy | Write Permission が External (SDCard) のとき |
| --- | --- |
| Error | Android ビルドを停止する |
| Warning | 警告を出してビルドを続ける |
| Allow External | Saven の警告を出さずにビルドを続ける |

Saven がこの設定を初めて読み込んだ時点ですでに External だったプロジェクトでは、既存の設定を尊重して **Allow External** が選ばれます。導入済みのプロジェクトでも、一度現在の値を確認してください。Build Policy を変更しても Unity 側の権限設定は変わりません。

</details>

### 公開時と保存先が違えばビルドを止める

Unity 6.3 以降では **Android Storage Location → Current setting** で現在値を確認できます。公開に使う設定を確認して **Settings Mode** を初めて **Release** に切り替えると、Saven がその値を基準値として記録します。

![Saven の Release モードで保存フォルダーや Android の Build Policy がロックされた設定画面](../../../assets/images/release-mode.webp)

Release モードでは **Save Folder Name** や **Build Policy** の編集がロックされます。Unity 側で Storage Location が変更された場合は、Android ビルド時に基準値と照合し、**値が異なる場合も、基準値が未記録の場合もビルドを停止します。**

ビルドが止まったら、まず公開版で使っていた値を確認しましょう。**Update Release Baseline…** は比較の基準を更新する操作です。端末のセーブファイルは移動しません。意図して保存先を変える場合は、先ほどの上書きアップデートを実機で試してから基準値を更新してください。[Release モードと基準値の詳細](../settings/#release-モード)

## 8. Saven のセーブファイルはどこにある？

例えば、次のようにモデルを登録したとします。

```csharp
SavenManager.Register<PlayerProgress>("progress.dat");
```

既定では `Application.persistentDataPath` の下にある `Saven/progress.dat` を使います。**Save Folder Name** を変更した場合は、`Saven` の部分を設定した名前に読み替えてください。

通常の保存先への書き込みに失敗し、[代替の保存先への切り替え](../data-safety/#別の保存先への切り替え)が成功した場合は、同じフォルダー内の `Recovery/progress.dat` が使われます。これは同じ保存フォルダー内での切り替えなので、Android の内部・外部ストレージ間の移行には使えません。

Editor で保存した値を確認するなら、Play を止めて **Window → Saven → Save File Viewer** を開きます。[Save File Viewer](../save-file-viewer/) は Editor 用です。[Editor Serializer Override](../serializers/#editor-だけ別の形式で保存する) でテキスト JSON 保存を有効にすると、Editor では末尾が `.editor.json` の別ファイルを使います。

Android 実機だけで続きから遊べない場合は、端末側のパスと保存結果を確認し、ファイルが見つかるのに読めないときは[セーブデータが消える・壊れる原因と対策](../save-data-loss/)を参照してください。
