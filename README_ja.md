[English](README.md) | 日本語

![Unity](https://img.shields.io/badge/Unity-6000.0%2B-black)
![iOS 13.0+](https://img.shields.io/badge/iOS-13.0%2B-black)
![Android API 23+](https://img.shields.io/badge/Android-API%2023%2B-black)

# 壊れにくく、中身が見える。Unity のセーブ管理

<p align="center">
  <img src="./website/src/assets/saven-logo.webp" alt="Saven ロゴ" width="324">
</p>

**Saven は、ゲームの進行や設定を端末に保存し、次の起動時に読み込む Unity プラグインです。**
C# のクラスを登録すると、読み込みから自動保存、破損時の復旧までを Saven が担います。

📖 **ドキュメント: [saven.ishix-jp.com/ja/](https://saven.ishix-jp.com/ja/)**

[インストール](#インストール) · [初めての保存](#クイックスタート) · [ドキュメント](#ドキュメント)

<img src="website/src/assets/images/viewer-edit.gif" alt="Save File Viewer でセーブを検索し、値を編集している様子" width="500">

*Save File Viewer で、セーブデータを検索してその場で値を変更できます。*

## Saven の特長

- **[数行で導入](#クイックスタート)** — 保存する型とファイル名を登録し、起動時に `Initialize()`、保存時に `Save<T>()` を呼ぶだけ
- **[中身が見える](https://saven.ishix-jp.com/ja/save-file-viewer/)** — Save File Viewer で値を検索・編集。スナップショットを残せば、ボス戦直前の状態にも戻せます
- **[壊れにくい](https://saven.ishix-jp.com/ja/data-safety/)** — 保存後にファイルを検証し、破損時はバックアップから自動復旧。容量不足時は [32 言語対応のダイアログ](https://saven.ishix-jp.com/ja/dialogs/) から再試行
- **[自動保存](https://saven.ishix-jp.com/ja/auto-save/)** — 一定間隔での保存と、アプリがバックグラウンドに移るときの保存を個別に設定
- **[暗号化](https://saven.ishix-jp.com/ja/encryption/)** — iOS Keychain / Android Keystore の鍵で AES-256-GCM を使用。アプリ独自の暗号化にも対応
- **[クラウド連携](https://saven.ishix-jp.com/ja/cloud-save/)** — お使いの SDK でセーブを送受信し、Saven で端末のデータと比較・復元
- **[保存形式を選べる](https://saven.ishix-jp.com/ja/serializers/)** — JsonUtility / Newtonsoft.Json / MemoryPack / MessagePack v3
- **[DI 対応](https://saven.ishix-jp.com/ja/di/)** — VContainer / Reflex で読み込み済みのセーブを `SaveState<T>` として注入

**Saven だけで、セーブを 100% 守れるわけではありません。** 端末の故障や紛失、アプリの削除までは防げないため、できれば[クラウドセーブ](https://saven.ishix-jp.com/ja/cloud-save/)と組み合わせて使ってください。

## インストール

Unity 6.0（6000.0）以降に対応しています。モバイルの対象は iOS 13.0 以降、Android API 23 以降です。

1. **Window → Package Manager** を開き、**+** から Git URL でのインストールを選びます。
2. 次の URL を入力して追加します。

   ```text
   https://github.com/IShix-g/Saven.git?path=/Packages/com.ishix.saven#v1
   ```

3. **Window → Saven → Settings** で **Create Settings** を押します。まずは既定の設定で試せます。

コードを書かずに試すには、Package Manager の **Saven → Samples** から [Save Test](Packages/com.ishix.saven/Samples~/SaveTest/README.md) をインポートし、`SaveTest.unity` を開きます。

## クイックスタート

Play するたびにレベルが 1 ずつ上がる例です。前回保存したレベルを、次の起動時に読み込めることを確認します。

`SaveExample.cs` を作り、次のコードに置き換えて、空の GameObject に 1 つだけ追加してください。独自の asmdef を使う場合は `Saven` を参照に追加します。

```csharp
using Saven;
using UnityEngine;

[System.Serializable]
public sealed class PlayerProgress
{
    public int Level = 1;
}

public sealed class SaveExample : MonoBehaviour
{
    void Awake()
    {
        // 起動時に一度だけ、保存する型とファイル名を登録して読み込む
        SavenManager.Register<PlayerProgress>("progress.dat");
        SavenManager.Initialize();

        var progress = SavenManager.Get<PlayerProgress>();
        Debug.Log($"読み込み Level {progress.Level}");

        progress.Level++;
        SavenManager.Save<PlayerProgress>();
        Debug.Log($"保存 Level {progress.Level}");
    }
}
```

1. 初回は Console に「読み込み Level 1」「保存 Level 2」と表示されます。表示を確認したら Play を止めます。
2. もう一度 Play して「読み込み Level 2」と表示されれば成功です。[Save File Viewer](https://saven.ishix-jp.com/ja/save-file-viewer/#表示する) で `progress.dat` の中身も確認できます。

ゲームへの組み込み方、保存のタイミング、復旧ダイアログの使い方は、[ドキュメントのクイックスタート以降](https://saven.ishix-jp.com/ja/#ゲームに組み込むとき)で説明しています。

## AI コーディング用スキル

Saven には AI コーディングエージェント向けのスキルが同梱されています。スキルを読み込んだエージェントは、モデルの登録、初期化、保存、復旧、自動保存、スキーマ移行、DI 連携のコードを Saven に合った書き方で書けます。

Unity AI Assistant はパッケージ内のスキルを自動で見つけるので、設定は不要です。Claude Code などの外部コーディングエージェントで使う場合は、Unity Editor で **Window > Saven > Copy AI Skill** を選び、コピー先のフォルダを選びます。

- スキルは選んだフォルダの `.claude/skills/saven/` と `.agents/skills/saven/` にコピーされ、結果は Console に表示されます。通常は Unity プロジェクトのルート（`Assets/` の親）を選びます。上の階層に Git リポジトリがある場合は、最初の確認画面で **Open Git Root** を選ぶと、そのルートからフォルダを選べます。選んだ場所は次回も使われます。
- コピーしたフォルダをリポジトリにコミットすると、チームの全員が同じスキルを使えます。
- Saven を更新したら、メニューを再実行してください。コピーがインストール中の Saven より古いと、Editor の起動時に Console へ警告が出ます。
- 再実行すると両方の `saven/` フォルダが丸ごと置き換わり、新しい版にないファイルも削除されます。プロジェクト独自の指示は、別のスキルやファイルに書いてください。

## ドキュメント

使い方の詳細、設定、実機性能、サンプルの説明は、ドキュメントサイトにまとめています。

- [ドキュメント（日本語）](https://saven.ishix-jp.com/ja/)
- [Documentation (English)](https://saven.ishix-jp.com/)

よく読まれるページ:

- [保存と読み込みの基本](https://saven.ishix-jp.com/ja/getting-started/)
- [セーブを壊さない仕組み](https://saven.ishix-jp.com/ja/data-safety/)
- [設定と Release モード](https://saven.ishix-jp.com/ja/settings/)
- [目的別ガイド](https://saven.ishix-jp.com/ja/guides/)

## ライセンス

Saven は [MIT ライセンス](LICENSE.md) です。
