# 保存と読み込みの基本

`SavenManager` を使って、セーブを登録・読み込み・保存する方法です。インストールと最小のコード例は [README](../../README.md#クイックスタート) を参照してください。

## 流れ

1. **Window → Saven → Settings** で **Create Settings** を押し、設定アセットを作ります。
2. 起動時に、保存するモデルを `Register<T>(fileName)` で登録します。
3. Unity のメインスレッドで `SavenManager.Initialize()` を呼びます。その場で読み込みが終わります。
4. 初期化が終わったら `SavenManager.Get<T>()` でモデルを取得します。
5. 値を変えたら `await SavenManager.SaveAsync<T>()` で保存します。

```csharp
SavenManager.Register<PlayerProgress>("progress.dat");
SavenManager.Register<GameSettings>("settings.dat", () => new GameSettings { volume = 0.8f });
SavenManager.Initialize();

var progress = SavenManager.Get<PlayerProgress>();
progress.level++;
await SavenManager.SaveAsync<PlayerProgress>();
```

- 初回起動でセーブがなければ、既定のモデルが返ります。`Register` に初期値を作る関数を渡すこともできます。
- 保存先は `Application.persistentDataPath/Saven/<ファイル名>` です。ファイル名はモデルごとに変えます。

## 設定をまとめて登録する

登録をひとまとめにしたい場合は `SavenConfiguration` を使います。DI やスキーマ移行、Importer もこの形で登録します。

```csharp
var configuration = new SavenConfiguration();
configuration.Register<PlayerProgress>("progress.dat");
SavenManager.Initialize(configuration);
```

## まとめて保存する

| API | 動作 |
| --- | --- |
| `SaveAsync<T>()` | 1 つのモデルを保存 |
| `SaveAllAsync()` | 登録済みのモデルをまとめて保存 |
| `BeforeSaveAll` | 一括保存の直前に 1 回呼ばれるイベント。ゲーム状態をモデルに書き戻すのに使います |
| `SaveCompleted` | 保存が終わったときのイベント。成功なら `true` |

一括保存は、すべてのモデルの準備が終わってから書き込みます。準備中にエラーが起きると、その回は何も書き込みません。

## 読み込み結果を確認する・リセットする

- `SavenManager.GetState<T>().LoadStatus` で、通常の読み込み・バックアップからの復旧・新規作成などを確認できます。
- `await SavenManager.ResetAsync<T>()` でセーブを消して既定値に戻します。リセット後はモデルが差し替わるので、`Get<T>()` で取得し直してください。

## セーブが壊れていたとき

読み込めず、バックアップからも復旧できないセーブがあっても、初期化は**初期データで完了**します。壊れたファイルは上書きされず、そのモデルの保存・リセット・一括保存は止まります。

| 確認する API | 内容 |
| --- | --- |
| `GetState<T>().LoadStatus` | `RecoveryPending` なら復旧待ち |
| `GetState<T>().PendingLoadError` | 読み込めなかった理由 |
| `HasPendingLoadRecovery` | 復旧待ちのモデルが 1 つでもあれば `true` |

Dialog Presenter を設定していれば、初期化の後に Saven が「もう一度読み込む」「はじめから遊ぶ」を表示します。ゲーム側で扱う方法は [保存できないときのダイアログ](dialogs.md#ゲーム独自の画面を出す) を参照してください。

復旧で `Model` が差し替わると `GetState<T>().Reloaded` が呼ばれます。モデルを保持している画面は、ここで取得し直してください。

## 初期化の完了を待つ

初期化する場所と、データを使う場所が別の場合に使います。

```csharp
// 初期化はしない。初期化済みならすぐ完了する
await SavenManager.WhenInitializedAsync();
var progress = SavenManager.Get<PlayerProgress>();
```

コールバックで受け取る場合は `SavenManager.OnInitialized(callback)` を使います。戻り値の `IDisposable` を `OnDisable` などで破棄すると、登録を解除できます。

初期化が失敗すると、待っている側にも同じ例外が伝わります。

## 同期と非同期の初期化

| API | 特徴 |
| --- | --- |
| `Initialize()`（標準） | その場で読み込みを終えます。DI の登録処理の中からも呼べます |
| `InitializeAsync()` | 非同期の Importer を登録した場合は必須です。JSON 系はワーカースレッドで読み込み、フレーム落ちを抑えます |

どちらも、復旧ダイアログは初期化の後に表示します。同じ構成での読み込みは 1 回だけです。非同期の Importer を登録していると、初期化後も同期の `Initialize()` は例外を投げます。

ワーカースレッドでの読み込みは **Settings → Save Settings → Allow Worker Deserialization** で切り替えられます（既定はオン）。問題が出た場合はオフにしてください。

## バージョンを固定してインストールする

Git URL の末尾に `#0.1.0` のように公開タグを付けます。

```text
https://github.com/IShix-g/Saven.git?path=/Packages/com.ishix.saven#0.1.0
```

## 関連

- [自動保存](auto-save.md)
- [DI 連携](di.md)
- [保存できないときのダイアログ](dialogs.md)
