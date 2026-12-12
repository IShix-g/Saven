# 保存と読み込みの基本

`SavenManager` を使って、セーブを登録・読み込み・保存する方法です。インストールと最小のコード例は [README](../../README.md#クイックスタート) を参照してください。

## 流れ

1. **Window → Saven → Settings** で **Create Settings** を押し、設定アセットを作ります。
2. 起動時に、保存するモデルを `Register<T>(fileName)` で登録します。
3. Unity のメインスレッドで `SavenManager.Initialize()` を呼びます。その場で読み込みが終わります。
4. 初期化が終わったら `SavenManager.Get<T>()` でモデルを取得します。
5. 値を変えたら `SavenManager.Save<T>()` で保存します。

```csharp
SavenManager.Register<PlayerProgress>("progress.dat");
SavenManager.Register<GameSettings>("settings.dat", () => new GameSettings { volume = 0.8f });
SavenManager.Initialize();

var progress = SavenManager.Get<PlayerProgress>();
progress.level++;
SavenManager.Save<PlayerProgress>();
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
| `Save<T>()` | 1 つのモデルを保存（完了を待たない） |
| `SaveAll()` | 登録済みのモデルをまとめて保存（完了を待たない） |
| `SaveAsync<T>()` / `SaveAllAsync()` | 上と同じ保存を、`await` で完了まで待てる形で行う |
| `BeforeSaveAll` | 一括保存の直前に 1 回呼ばれるイベント。ゲーム状態をモデルに書き戻すのに使います |
| `SaveCompleted` | 保存が終わったときのイベント。成功なら `true` |

一括保存は、すべてのモデルの準備が終わってから書き込みます。準備中にエラーが起きると、その回は何も書き込みません。

## 保存の流れ

`Save<T>()` / `SaveAsync<T>()` を呼ぶと、Saven は次の順に処理します。

1. `BeforeSave` / `BeforeSaveAll` を呼び、モデルを取り出します。
2. シリアライズします。暗号化を有効にしていれば、ここで暗号化します。
3. 一時ファイル（`<ファイル名>.saven.tmp`）に書き込み、ディスクまで確実に書き切ります。
4. 一時ファイルを本体と差し替えます。直前の本体は、そのままバックアップになります。
5. **Verify After Save** がオンなら、ワーカースレッドで本体を読み直して検証します。ゲームは止まりません。
6. `SaveCompleted` を呼びます。

途中でアプリが落ちても、本体かバックアップのどちらかは必ず残ります。詳しくは [セーブを壊さない仕組み](data-safety.md) を参照してください。

スナップショットはメインスレッドで取り出し、再生中の手動保存はファイルをバックグラウンドで書き込みます。WebGL、再生していない Editor、Pause 時には同期で書き込みます。保存中に呼んだ場合は順番待ちになり、前の保存が終わってから書き込みます。続けて何度呼んでも、待っている間の要求は 1 回の書き込みにまとめます。

## 保存の使い方

### 基本は Save で保存する

ふだんの保存は `Save<T>()` を、全モデルをまとめて保存するには `SaveAll()` を使います。DI で受け取った `SavenService` でも同じように呼べます。

```csharp
SavenManager.Save<PlayerProgress>();
SavenManager.SaveAll();
```

- 完了を待たずに戻ります。呼び出しから戻った時点で、書き込みが終わっているとは限りません。
- 失敗は `Debug.LogException` に記録されます。結果は `SaveCompleted` イベントでも受け取れます。

```csharp
SavenManager.SaveCompleted += (type, succeeded) =>
{
    if (!succeeded)
        Debug.LogWarning($"{type.Name} を保存できませんでした");
};
```

### 保存回数と UTC の保存時刻を取得する

初期化した後、ゲームスレッドから `TryGetSaveMetadata<T>()` を呼びます。直前の保存の値が必要な場合は、`SaveAsync<T>()` の完了を待ってから取得します。

```csharp
if (SavenManager.TryGetSaveMetadata<PlayerProgress>(out var saveCount, out var savedUtc))
    Debug.Log($"保存 {saveCount} 回目、UTC {savedUtc:O}");
```

ファイルがまだなければ `false` が返ります。ヘッダーの破損や読み取りエラーは例外で通知されます。バックアップからロード済みの場合は、そのバックアップの値を返します。暗号化セーブではヘッダーだけを認証・復号します。データ本体の検証は通常のロードで行います。DI で利用する `SavenService` にも同じ API があります。

### SaveAsync で完了を待つ

次のような場面では、`SaveAsync<T>()` / `SaveAllAsync()` を `await` してください。

- 保存してからシーン遷移やアプリ終了をするなど、順番が大事なとき
- 失敗したときに、ゲーム側で何かしたいとき

```csharp
await SavenManager.SaveAsync<PlayerProgress>();
SceneManager.LoadScene("Title"); // 保存が終わってから遷移する
```

失敗は `await` で例外として返ります。

```csharp
try
{
    await SavenManager.SaveAsync<PlayerProgress>();
}
catch (Exception error)
{
    Debug.LogException(error);
}
```

容量不足などで書き込めなかったときは、`Save` と `SaveAsync` のどちらでも [保存できないときのダイアログ](dialogs.md) が表示されます。ただし、次の 2 つを両方満たす場合に限ります。

- Dialog Presenter を設定している
- Recovery Dialog Mode が Game Managed ではない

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

### どちらを使うか

迷ったら `Initialize()` を使ってください。戻った時点で初期化が終わっているので、次の行からすぐ `Get<T>()` できます。

```csharp
void Awake()
{
    SavenManager.Initialize();
    var progress = SavenManager.Get<PlayerProgress>(); // すぐ使える
}
```

`Awake` や `Start`、DI コンテナを組み立てる処理の中で初期化する場合は、`Initialize()` が向いています。

`InitializeAsync()` を選ぶのは次の場合です。

- 非同期の Importer（`ISavenAsyncImporter<T>`）を登録している
- セーブが大きく、ロード画面のアニメーションなどを止めずに読み込みたい

```csharp
async void Start()
{
    await SavenManager.InitializeAsync();
    var progress = SavenManager.Get<PlayerProgress>();
}
```

ワーカースレッドで読み込むのは、JsonUtility と Newtonsoft.Json で、スキーマ移行を登録していない場合です。それ以外のシリアライザ、またはスキーマ移行を登録している場合は、`InitializeAsync()` でもメインスレッドで読み込みます。移行処理はゲーム側のコードなので、メインスレッドで動かします。

## シリアライザの選び方

既定の JsonUtility は追加パッケージなしで使えて手軽です。製品として出すゲームでは、**MemoryPack** への切り替えをおすすめします。

| 形式 | サイズ | 読み込み時間 |
| --- | ---: | ---: |
| JsonUtility | 680 KB | 58 ms |
| MemoryPack | 330 KB | 18 ms |

Pixel 3a 実機での計測です（所持品 10,000 件のデシリアライズ、中央値）。

- **速い**: 読み込みは JsonUtility の約 3 分の 1 です。
- **小さい**: ファイルは約半分なので、書き込みや保存後の検証も軽くなります。
- **型に強い**: JsonUtility では扱えない `Dictionary` なども保存できます。

サイズを最小にしたい場合は、MessagePack v3（200 KB）も選べます。

- 開発中に Editor だけ JSON で保存したい場合は、**Editor Serializer Override** を使います（[シリアライザ](serializers.md#editor-だけ別の形式で保存する)）。
- 形式は、**リリース前に決めてください**。公開後に形式を変えると、既存のセーブが読めなくなります（[Release モード](settings.md#release-モード)）。

導入方法は [シリアライザ](serializers.md) を参照してください。

## バージョンを固定してインストールする

Git URL の末尾に `#0.1.0` のように公開タグを付けます。

```text
https://github.com/IShix-g/Saven.git?path=/Packages/com.ishix.saven#0.1.0
```

## 関連

- [自動保存](auto-save.md)
- [DI 連携](di.md)
- [保存できないときのダイアログ](dialogs.md)
