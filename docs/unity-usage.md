# Saven の使い方

対応環境、インストール、最小のコード例は [Unity プロジェクトの README](../README.md) を参照してください。

## インストールするバージョンを固定する

README の Git URL はリポジトリの既定ブランチを参照します。公開タグを選んでインストールする場合は、`?path=...` の後ろに `#0.1.0` のように公開済みのバージョン番号を追加します。

設定アセットは実行時に `Resources` から読み込まれます。起動時に設定アセットが見つからない場合は、**Window → Saven → Settings** で **Create Settings** を押し、`Assets/Resources/SavenSettings.asset` が作成されたことを確認してください。

## SavenManager で保存と読み込みを行う

1. Unity の **Window → Saven → Settings** で設定アセットを作成します。
2. アプリの起動処理で `SavenManager.Register<T>(fileName)` をモデルごとに呼び、すべて登録してから Unity のメインスレッドで `await SavenManager.InitializeAsync()` を呼びます。設定をひとまとめにする場合は `SavenConfiguration.Register<T>()` で登録し、`await SavenManager.InitializeAsync(configuration)` に渡せます。
3. 初期化が完了したら `SavenManager.Get<T>()` でモデルを取得し、ゲーム状態に反映します。セーブが存在しない初回起動では既定のモデルを取得できます。`Register` の引数に初期値を作る関数を渡すこともできます。
4. モデルを更新したら `await SavenManager.SaveAsync<T>()` を呼びます。登録済みのモデルをまとめて保存する場合は `await SavenManager.SaveAllAsync()` を使います。

`SavenManager.BeforeSaveAll` に登録すると、手動の一括保存と、定期・休止・終了時の一括保存で1回呼ばれます。休止時は `BeforePauseSave` が先です。全モデルの `BeforeSave` が終わった後に全モデルのスナップショットを取得し、全部そろってから書き込みます。書き込み中にモデルを変更した場合は、次回の保存に反映されます。

一括保存の準備中に単体保存やリセットを要求すると、一括保存の書き込み要求の後ろに並びます。保存前のコールバックから処理の完了を同期的に待つことはできません。別の一括保存を始める場合は、保存前のコールバックから戻った後に呼びます。

`BeforeSaveAll`、モデルの `BeforeSave`、スナップショット取得のいずれかが失敗した場合、その回の一括保存は書き込み前に中止されます。書き込み開始後のエラーはファイルごとに処理され、再試行では最初の保存時に取得したデータを使います。

ファイル名には `progress.dat` のような単一の名前を指定します。複数のモデルはそれぞれ異なるファイル名で登録します。既定の保存先は `Application.persistentDataPath/Saven/<ファイル名>` です。

`SavenManager.GetState<T>().LoadStatus` で初期化時の読み込み結果を確認できます。登録したセーブを消去して既定値に戻すには `await SavenManager.ResetAsync<T>()` を呼びます。リセットすると状態の `Model` が差し替わるので、以降は `Get<T>()` または `SaveState<T>.Model` で取得し直します。

## 保存モデルのスキーマを移行する

同じシリアライザーとファイル名を使い、旧モデルと現行モデルへの変換を登録します。
次の例では、スキーマ1の `Gold` をスキーマ2の `Coins` に引き継ぎます。

```csharp
[System.Serializable]
public sealed class ProgressV1
{
    public int Gold;
}

[System.Serializable]
public sealed class ProgressV2
{
    public int Coins;
}
```

```csharp
var configuration = new SavenConfiguration();
configuration.Register<ProgressV2>("progress.dat", schemaVersion: 2);
configuration.RegisterMigration<ProgressV1, ProgressV2>(
    old => new ProgressV2 { Coins = old.Gold });
await SavenManager.InitializeAsync(configuration);
```

`RegisterMigration` は現行モデル型の `Register` の後に呼びます。移行元を省略すると、登録したスキーマの直前のバージョンを使います。
たとえば現行スキーマが3で、スキーマ1から直接移行する場合は `fromSchemaVersion: 1` を指定します。
同じモデル型のまま値を補正する場合は、2つの型引数に同じ型を指定できます。

旧ファイルは変換に成功しても読み込み時点ではそのまま残ります。次の通常の保存で現行スキーマを書き込みます。
変換処理が例外を投げるか `null` を返した場合は、初期化が失敗し、元のセーブやバックアップが残ります。
移行を登録したセーブは初期化を呼び出したスレッドで読み込みます。
`SaveStore` を直接使う場合は、読み込みの前に `RegisterMigration<ProgressV1, ProgressV2>(1, migrate)` を呼びます。

## 旧セーブをSavenへ引っ越す

旧ストレージから読み込み、現在の保存モデルを返すクラスに `ISavenImporter<T>` を実装します。
旧セーブのパスやクラウドクライアント、旧形式からの変換処理はImporter側で管理します。

```csharp
var configuration = new SavenConfiguration();
configuration.Register<Progress>("progress.dat")
    .WithImporter(new ImportLegacy());
await SavenManager.InitializeAsync(configuration);
```

Savenは通常の読み込みとバックアップ復旧を試し、セーブがなかった場合だけ `TryImportAsync()` を待ちます。
中断した初回保存の一時ファイルだけが残っている場合は、読み込めるファイルを先に復旧します。書き込みが途中で終わった一時ファイルは `CorruptSaves` に退避してから引越しを続けます。
モデルが返れば現行形式で保存し、`Imported` の状態で初期化を完了します。旧セーブが存在しない場合は `null` を返すと、通常の新規作成に進みます。
同期の `Initialize()` で引越しが必要になった場合は、`InitializeAsync()` を使うよう例外を返します。

通信、読み込み、変換、保存に失敗した場合は、対象ファイル名、処理段階、例外の詳細を Unity Console に記録します。
**Saven Default** で Dialog Presenter を設定していれば、通常の読み込みと同じ「再試行」「最初から始める」を表示します。
再試行では旧データの取得からやり直します。最初から始める場合は旧データを保持し、初期データの保存が成功してから初期化を完了します。
復旧画面を設定していない場合、または初期データの保存に失敗した場合は、例外を呼び出し元へ返します。
旧ファイルはSavenの保存先とは別にし、Importerから変更や削除を行わないでください。
Importerの中で引越し先の `SavenManager.WhenInitializedAsync()` を待たないでください。
引越し先の現行セーブをクラウドから同期するアプリでは、同期を済ませてからSavenを初期化します。

## Editor の Play 中に名前付きスナップショットを作る

初期化が完了したら、ボス戦の直前など任意のタイミングで、Unity のメインスレッドから呼び出せます。

```csharp
await SavenManager.SaveSnapshotAsyncOnEditor<PlayerProgress>("ボス戦直前");
```

Editor では登録済みの1モデルを通常どおり保存し、そのとき書き込んだファイルを名前付きのスナップショットに残します。
タスクは両方の書き込みが終わると完了します。セーブ本体を書き込んだ後にスナップショットの保存が失敗した場合、
タスクには例外が伝わり、書き込み済みの本体は保持されます。
Play 停止後に **Save File Viewer → Snapshots** から確認できます。
Player でも同じ呼び出しを書けます。Player ではセーブやスナップショットを書き込まず、完了済みのタスクを返します。

## 非同期で初期化する

`InitializeAsync()` は登録済みのセーブを読み込みます。モデルは初期化の完了後に取得してください。`OnSavenInitialize()` とモデルの反映はメインスレッドで実行されます。

**Window → Saven → Settings → Save Settings → Allow Worker Deserialization** は既定でオンです。非同期初期化では、対応する JsonUtility と Newtonsoft.Json のロードをワーカーに移します。MemoryPack、MessagePack、iOS・Android Player の設定経由のストア、WebGL Player は呼び出し元でロードします。ロードに問題が出た場合は、この設定をオフにして同じセーブで再試行できます。

カスタムシリアライザーは、デシリアライズとそのコールバックがワーカーで安全に実行できる場合、既存の `ISavenSerializer` に加えて任意の `ISavenWorkerDeserialization` を実装し、`PreferWorkerThreadForDeserialization` を `true` にすると対象になります。

## 別のオブジェクトで初期化完了を待つ

ゲームの起動処理が初期化を担当する場合、データを使うオブジェクトは Unity のメインスレッドで `await SavenManager.WhenInitializedAsync()` を呼び、その後で `Get<T>()` を使えます。このメソッドは初期化を開始せず、初期化済みならすぐに完了します。同期の `Initialize()` と非同期の `InitializeAsync()` の両方に対応します。

コールバックを使う場合は `SavenManager.OnInitialized(callback)` で登録できます。初期化が成功するとメインスレッドで一度だけ呼ばれ、登録時点ですでに初期化済みならその場で実行されます。待機中の登録を解除するには、返された `IDisposable` を `OnDisable` などで破棄してください。

初期化が失敗すると、待機中のタスクにも同じ例外が伝わります。再試行時には新しい待機タスクが作られます。解除されていないコールバックは、再試行が成功したときに呼ばれます。

## DI コンテナから読み込んだデータを使う

各連携は、対応する UPM パッケージがある場合に有効になります。VContainer は `VCONTAINER_ENABLED`、Reflex は 14.5.0 以降で `REFLEX_ENABLED` が定義されます。

### VContainer

未導入の場合は、Package Manager の **Add package from git URL…** から次の URL を追加します。

```text
https://github.com/hadashiA/VContainer.git?path=VContainer/Assets/VContainer
```

独自の asmdef を使うコードからは `VContainer` と `Saven` を参照します。登録拡張の名前空間は `Saven.Integrations.VContainer` です。

`LifetimeScope.Configure(IContainerBuilder builder)` で `builder.RegisterSaveState<PlayerProgress>(service)` を呼び、初期化済みの `SavenService` を渡します。状態を受け取る既存の `MonoBehaviour` は、たとえば `builder.RegisterComponent(view)` で注入対象にできます。[VContainer Test](../Packages/com.ishix.saven/Samples~/VContainerTest/README.md)

### Reflex

Reflex 14.5.0 以降を導入します。独自の asmdef を使う場合は `Reflex` と `Saven` を参照します。登録拡張の名前空間は `Saven.Integrations.Reflex` です。

`IInstaller.InstallBindings(ContainerBuilder builder)` でも、同じ `builder.RegisterSaveState<PlayerProgress>(service)` を使います。サンプルでは `ContainerScope` を設定したシーンで、`[SourceGeneratorInjectable]` を付けた `partial` なコントローラーに `[Inject]` メソッドで注入します。[Reflex Test](../Packages/com.ishix.saven/Samples~/ReflexTest/README.md)

### ランタイムと Edit Mode で同じ DI 登録を使う

実ゲームでは DI の有無に関係なく `SavenManager` で初期化します。保存先とシリアライザーは Saven Settings から取得します。起動時に Saven 標準の復旧画面を使う場合は、コンテナを組み立てる前に `await SavenManager.InitializeAsync(configuration)` を完了させます。

```csharp
SavenManager.Initialize(configuration);
var saves = SavenManager.GetInitializedService();
builder.RegisterSaveState<PlayerProgress>(saves);
```

Editor の Play Mode とビルド済みの Player では `SavenManager`、Edit Mode では `SavenInitializer` を使います。実行モードに合わない初期化は、利用する API を示す `InvalidOperationException` になります。Edit Mode テストでは `SavenConfiguration` に一時フォルダーをルートとして指定し、終了時に片付けます。ファイルはその配下の **Save Folder Name** に保存されます。フォルダー名とシリアライザーには Saven Settings の値が使われ、Editor では **Editor Serializer Override** も適用されます。

```csharp
var configuration = new SavenConfiguration(saveDirectoryRoot: testDirectory);
configuration.Register<PlayerProgress>("progress.dat");
var saves = SavenInitializer.Initialize(configuration);
builder.RegisterSaveState<PlayerProgress>(saves);
```

### 注入後の読み込み結果と保存

どちらのコンテナでも、必要な型だけなら `RegisterSaveState<T>(service)`、すべてなら `builder.RegisterAllSaveStates(service)` を使います。注入された `SaveState<T>` は渡したサービスが保持する状態と同じインスタンスです。読み込み結果は `LoadStatus`、モデルは `Model` で参照します。

コンポーネントから保存も行う場合は、同じサービスを VContainer の `builder.RegisterInstance(service)` または Reflex の `builder.RegisterValue(service)` で登録します。テストでも同じコンポーネントが、注入されたサービスの保存先を使います。

たとえば VContainer で `builder.RegisterComponent(view)` に渡したコンポーネントは、次のように状態とサービスを受け取ります。`PlayerProgress` は README の保存モデルです。

```csharp
using System.Threading.Tasks;
using Saven;
using UnityEngine;
using VContainer;

public sealed class ProgressView : MonoBehaviour
{
    SaveState<PlayerProgress> _state;
    SavenService _saves;

    [Inject]
    void Construct(SaveState<PlayerProgress> state, SavenService saves)
    {
        _state = state;
        _saves = saves;
    }

    public int Level => _state.Model.level;

    public Task SaveLevelAsync(int level)
    {
        _state.Model.level = level;
        return _saves.SaveAsync<PlayerProgress>();
    }
}
```

## 設定

Unity の **Window → Saven → Settings** を開き、**Create Settings** で
`Assets/Resources/SavenSettings.asset` を作成します。
**Save Folder Name** は `Application.persistentDataPath` 配下の保存フォルダー名です。
初期値は `Saven` です。`SavenManager` で登録したファイルもこのフォルダーに保存されます。

ランタイムでは `SavenSettings.LoadFromResources()` でアセットを読み込めます。
設定アセットが未作成の場合は `null` を返します。

**Settings Mode** は、設定画面と設定アセットの Inspector で共通です。初期値は **Development** です。
公開時などに **Release** に切り替えると、**Save Folder Name**、**Serializer**（個別のオプションを含む）、
**Encrypt Saves** と、Saven Settings の **Android Write Permission → Build Policy** が読み取り専用になります。
Unity の Player Settings にある Android の Write Permission は、引き続き Unity 側で設定します。
**Editor Serializer Override** や自動セーブ設定は引き続き編集できます。
**Development** に戻すときは確認が表示されます。モードの切り替えで設定値自体は変わりません。
選択したモードは `ProjectSettings/SavenEditorSettings.asset` に記録されるので、Git で共有できます。

最初に **Release** に入ると、iOS の **Signing Team ID** を基準値として記録します。Unity 6.3 以降では Android の **Storage Location** も記録します。
**Development** に戻してから再度 **Release** にしても、記録した基準値は保持されます。
基準値を変更する場合や、既存プロジェクトで未記録の項目を登録する場合は、
**Settings Mode → Update Release Baseline…** で両方の記録値と現在値を確認して承認してください。
公開済みアプリで保存先を変更する場合は、承認する前に旧版からの上書き更新で既存セーブを読み込めるか実機で確認してください。

Unity 6.3 以降では、Release 中に **Storage Location** が基準値と異なる場合や、基準値が未記録の場合は Android ビルドが失敗します。
iOS Player Settings に **Signing Team ID** がなければ、Unity の **Preferences → External Tools** の既定値を使います。
Release 中の iOS ビルドで記録値との差が見つかると、暗号化セーブに必要な Keychain の鍵へアクセスできなくなる可能性を警告し、ビルドは続行します。

**Serializer** の既定は **JSON** です。Unity の `JsonUtility` を使い、
Editor と Player でシリアライズ対象のフィールドを扱います。

**MessagePack** を使うには、Unity パッケージ `com.github.messagepack-csharp` の 3.1.12 以降の 3.x と、対応する NuGet パッケージ（`MessagePack`、`MessagePack.Annotations`、`MessagePackAnalyzer` とその依存先）を導入します。**Window → Saven → Settings** で **Serializer** に **MessagePack** を選び、Editor でも同じ設定を使うには **Editor Serializer Override** を **None** にします。

IL2CPP 用のフォーマッターを生成するため、モデルを次のように定義します。既存セーブを引き続き読む場合は、各フィールドのキーを維持してください。

```csharp
[MessagePack.MessagePackObject]
public sealed partial class PlayerProgress
{
    [MessagePack.Key(0)]
    public int Level { get; set; }
}
```

**MemoryPack** を使う場合は、`com.cysharp.memorypack` 1.22.0 以上と対応する
MemoryPack の NuGet パッケージを導入し、設定で選択します。UPM パッケージの
バージョンに応じて Saven のアセンブリで `MEMORY_PACK_ENABLED` が有効になります。

`com.unity.nuget.newtonsoft-json` 3.0.2 以上がプロジェクトにある場合は、
**Newtonsoft.Json** も選べます。Saven のインストール時にこのパッケージを追加する必要はありません。

**Editor Serializer Override** を設定すると、Editor でだけ選択したシリアライザーを
`ResolveSerializer()` が返します。Player は **Serializer** を使います。

**Editor Serializer Override** で標準 JSON または **Newtonsoft.Json** を選ぶと、**Editor Text Saves** は既定でオンになります。
オフにすると、選択したシリアライザーの出力を従来のバイナリ形式で保存します。**Editor Text Saves** がオンの場合、
Editor では `save.editor.json` に整形済みの
JSON を保存します。ファイルを開くと `schemaVersion` とモデルの `data` を確認できます。
Editor JSON の保存先は通常の保存や Editor Serializer Override の保存先と分かれており、
バックアップは `save.editor.json.bak` に作られます。この設定を有効にしている間、
Editor での保存には選択した JSON シリアライザーを使います。独自の JSON シリアライザーも
`ISavenJsonSerializer` を実装することで利用できます。`Minify` と `EditorJsonSaves` は
実装側で決めます。設定ウィンドウの **Serializer** と **Editor Serializer Override** には、
選択したシリアライザーのシリアライズ対象フィールドが表示されます。
`EditorJsonSaves` は Editor Override に選んだインスタンスに適用されます。
Editor で MemoryPack などのバイナリシリアライザーを使う場合、この項目は表示されません。
Editor Override を設定すると、端末暗号化が有効なプロジェクトでも Editor 専用ファイルで動作確認できます。

JSON 系プリセットの **Minify** をオンにすると、改行やインデントを省いて出力します。
初期値は標準 JSON ではオフ、Newtonsoft.Json ではオンです。

## 保存済みデータを Unity Editor で編集する

Editor で保存またはロードに成功すると、Saven は **Assets/Editor/SavenSaveCatalog.asset** に
Viewer 用の情報を登録します。保存フォルダーからの相対ファイル名、モデル型、スキーマバージョン、
使用したシリアライザーと形式を記録します。同じファイルは固定 ID で照合して更新します。
値だけの変更で登録情報が同じ場合、アセットも変わりません。
このアセットは Git で共有できます。未登録の既存セーブは、Editor で一度ロードに成功すると登録されます。

1. Play 中にセーブをロードするか保存し、Play を終了します。
2. **Window → Saven → Save File Viewer** で、実際のファイル名を選びます。
3. 矢印で入れ子を開いて値を確認します。変更する場合は **Edit Mode** をオンにし、編集後に **Save** で上書きします。**Refresh** はファイルを読み直します。

Viewer を開いたときや Play が終了したときは閲覧モードになります。**Edit Mode** をオフにしても未保存の変更は保持され、
再度オンにすると保存できます。

上部ツールバー右端の鍵で、値の編集・保存とスナップショットの復元・削除をロックできます。
ロック中も閲覧・検索・スナップショットの作成ができ、未保存の編集は保持されます。
初回はアンロックで、以降はプロジェクトごとに最後の鍵の状態を復元します。

一覧は設定済みの保存ディレクトリに実在する主ファイルから取得します。**Refresh** で一覧も
更新します。バックアップと書き込み用の一時ファイルは除外します。対応するモデルが登録されて
いないファイルも名前は表示します。
通常のバイナリと Editor Override のバイナリはそれぞれのシリアライザーで開きます。
JSON Override の場合、**Editor Text Saves** のオン・オフに関係なく、存在する
`.editor.json` と `.editor.dat` を選べます。編集にはカタログのシリアライザーと
スキーマバージョンに合う設定が必要です。

入れ子のクラス・構造体の公開フィールドと、一次元配列・`List<T>` の既存要素を展開できます。
編集できる値は、文字列・数値・真偽値・enum です。折りたたんだ行の変更も **Save** で保存します。
配列・リストの要素数や順番は固定です。
対応するシリアライザーで読み込んだ `Dictionary<TKey, TValue>` は、キーごとに展開して既存の値を編集できます。
キー、項目の追加・削除は編集対象外です。
**Option**（macOS）または **Alt**（Windows）を押しながら行の矢印をクリックすると、その枝全体を開閉できます。
**Field** 見出し左の **Collapse All** アイコンは全階層を閉じます。
上書き前にファイルの更新と編集値の再読み込みを確認し、直前のファイルを `.before-edit.bak`
に残します。設定が対応するローカルの主ファイルを編集対象とします。
標準の `JsonUtility` では、日時・GUID・Dictionary など未対応の型を
`(unsupported by JsonUtility)` と表示します。同じモデル内の対応フィールドは通常どおり表示します。
モデル型を通じて再シリアライズするため、現行モデルにない項目の保持が必要なファイルは、
その項目を読めるモデルで開いてください。

### 最後の保存や復旧を確認する

Save File Viewer でファイルを選ぶと、**Last save** に最後に保存した時刻ときっかけが表示されます。
手動保存、定期自動保存、アプリの休止や終了、Viewer からの保存・復元、Snapshot 作成時の保存を区別します。
復旧した履歴があれば、**Last recovery** に時刻と、実際に読み込んだバックアップや一時ファイルの名前が表示されます。
復旧できず初期値に戻った場合も、ここで確認できます。

記録は Editor で観測したものをプロジェクトの `Library` に保存します。Play 中も、選択しているモデルの記録は保存後に更新されます。

### セーブを名前付きのスナップショットに残す

Play を停止し、**Save File** 行の右端にある **Snapshots** を押して、右側のパネルを開きます。
パネルの左下をドラッグして幅と高さを調整できます。
**Create Snapshot…** を押して **Title** を入力し、**Create** を押すとディスク上の保存済みファイルがコピーされます。
編集中の値を含めたい場合は、先に **Save** を押します。

**Saved Snapshots** には、端末の言語・地域設定とタイムゾーンに合わせた保存日時が表示されます。
行を押すと、その行の下に操作ボタンが開き、テーブルに値が読み取り専用で表示されます。
開けるのは一度に1件で、見切れる場合は一覧が自動でスクロールします。同じ行をもう一度押すと通常の表示に戻ります。
**Delete…** で確認してから履歴を削除できます。
復元するときは **Restore…** を押し、確認画面で **Overwrite Save** を選びます。
復元先のファイルは `.before-restore.bak` に退避されます。

### フィールド名・型・値を検索する

テーブル上の検索欄に、フィールド名、`player.inventory[3].count` のようなパス、型名、または値を入力します。
大文字と小文字を区別せず、折りたたまれている項目も検索します。一致した項目の親が開き、該当する **Field**・**Type**・**Value** の列が強調表示されます。
同じ行で複数の列が一致した場合は、一致した列をすべて強調し、検索結果は1件として数えます。
**↓** と **↑**、または Enter と Shift+Enter で結果を移動できます。検索欄を空にすると、検索で一時的に開いた枝が閉じます。

Play 中のプレビューでも検索できます。ライブ値の自動更新では一致結果を保持します。
結果を移動するか **Refresh** を押すと、その時点の値と構造で一致を見直します。

### Play 中にメモリ上のモデルを確認する

Play を開始すると、同じ Viewer が **Play Mode Preview** に切り替わります。
SavenManager に登録され、初期化済みのモデルを読み取り専用で確認できます。
**Refresh** は選択中のモデルの現在値を読み直します。
**Auto Refresh** をオンにすると、選択モデルの値を1秒ごとに読み直します。
Play 中だけ使えます。初回はオフで、以降はプロジェクトごとに最後に選んだ状態を記憶します。
Package Manager の **Saven → Samples → ViewerPreview** から、Game ビューで値を変えて確認できるサンプルをインポートできます。

Play 中も **Preview Model** 行の **Snapshots** を使えます。**Create Snapshot…** を押すと、
選択中のモデルの現在値をセーブし、その内容を名前付きで残します。
履歴を開いている間はその値を表示し、閉じると現在の値に戻ります。
一覧を開いている間にゲーム側から同じモデルのスナップショットを作成すると、新しい履歴が自動で追加されます。
**Delete…** は Play 中でも、確認後に選択した履歴を削除できます。
**Restore…** は Play 停止後に使えます。

Play を停止すると、見ていたモデルのセーブファイルが存在する場合はそのファイルを選びます。
**Snapshots** を開いていた場合は、同じファイルの一覧を開き直します。
Play 前の未保存の編集がある場合は、そのファイルを優先します。
元のファイルが同じならツリーの開閉状態と未保存の編集が戻ります。
ファイルが変更または削除されていた場合は編集を退避したままにし、**Copy Pending Edits** で取得できます。

## SaveStore でファイルを直接扱う

保存や読み込みのタイミングを自分で管理する場合は、設定アセットから `CreateSaveStore()` で
`SaveStore` を作成します。標準 JSON では、保存対象を `[Serializable]` なクラスのフィールドに
定義します。以下のように、同じ型を保存と読み込みに使います。

```csharp
using System;
using Saven;

[Serializable]
public sealed class GameSaveData
{
    public int level;
}
```

```csharp
var settings = SavenSettings.LoadFromResources();
var store = settings.CreateSaveStore(schemaVersion: 1);

if (!store.TryLoad<GameSaveData>(out var data, out var recoveredFromBackup))
    data = new GameSaveData { level = 1 };

store.Save(data);
```

既定の保存先は `Application.persistentDataPath/Saven/save.dat` です。
保存は同じフォルダーの一時ファイルへ書き込んでから本体を差し替え、直前の本体を
`save.dat.bak` に残します。保存時は旧ファイルを読み直さないため、バックアップにも以前の破損が引き継がれる場合があります。
バックアップから復旧した直後の保存では、復旧に使ったバックアップを保持します。Editor Override を使う場合のファイル名は、バイナリ保存なら `save.editor.dat`、テキスト保存なら `save.editor.json` です。

`TryLoad` が `false` を返すのは、本番とバックアップの両方にファイルがない場合です。
バックアップから読み込めた場合は `recoveredFromBackup` が `true` になります。
本体とバックアップの両方が破損している場合は、同じセーブ先の `<ファイル名>.saven.tmp` を検証し、
正常なら本体へ昇格して読み込みます。旧版のランダム名の一時ファイルはセーブ先を特定できないため、復旧対象外です。
ファイルが破損して復旧できない場合は `InvalidDataException`、保存形式・スキーマ・
シリアライザーが一致しない場合は `NotSupportedException` が発生します。
ロードせずに直接 `Save` を呼ぶと、既存ファイルの形式やスキーマも確認せずに差し替えます。
既存データとの互換性を確認する場合は先にロードし、形式やスキーマを切り替える際は移行処理を用意してください。

## 保存後検証付きバックアップ

**Window → Saven → Settings → Save Settings → Verify After Save** の初期値はオンです。
保存完了は本体の差し替え時に通知され、その後、ワーカーが最新の本体を分割して読み、
書き込み時の SHA-256 と照合します。暗号化していても照合には復号が不要です。
WebGL Player では従来の保存経路を使用します。

旧本体は `*.saven.backup.*` として残ります。連続保存時は候補を通常3件までに抑え、
最新の本体が照合を通過した時点で、最後に検証済みのバックアップを優先して1件残します。
従来の `.bak` も復旧対象です。本体が破損していた場合は、残っている候補を新しい順に試します。

`SaveStore.LatestVerification`、`SaveSession<T>.LatestVerification`、
または `GetState<T>().LatestVerification` で直近の検証を待てます。
`false` は照合またはファイル操作の失敗、キャンセルは次の保存などで確認対象から外れたことを表します。
失敗時はバックアップを保持し、再保存するかは呼び出し側が判断します。

## ローカルセーブの暗号化

**Window → Saven → Settings → Encrypt Saves** で有効にします。初期値はオフです。
オンの場合、新しく書き込むセーブは AES-256-GCM で暗号化します。
iOS では Keychain と CryptoKit、Android では Android Keystore を使用します。
対象は iOS 13 以上と Android API 23 以上の Player です。Editor で試すには
**Editor Serializer Override** を設定し、暗号化されない Editor 専用ファイルを使います。

同じ保存ファイル名で暗号化設定を切り替えられます。本体とバックアップはそれぞれのヘッダーに従って読み込み、
次のセーブは現在の設定で書き込みます。既存のバックアップは通常の保存・復旧ルールで引き継がれます。
端末の鍵が見つからない場合はバックアップからの復旧を試みます。復旧できなかった場合は、
[保存セッションの再試行と初期化](#保存セッション)の流れに従います。バックアップから復旧した場合は、理由を Unity Console に記録します。
シリアライザが異なる場合は、ファイルに記録された形式 ID と現在の設定の形式 ID をエラーに表示します。
互換性やストレージアクセスなどの問題で読み込めなかったセーブは、元データを守るため保存を停止します。
端末固有の鍵を使うため、アプリの完全な再インストールや別端末への復元は保証されません。

端末に紐づくセーブが OS のバックアップから戻らないようにする場合は、利用アプリで保存フォルダーを
バックアップ対象から除外してください。iOS は `isExcludedFromBackup`、
Android は対象 API に応じた `fullBackupContent` / `dataExtractionRules` の
`external` ドメインを使います。

Android で R8 の Minify を有効にしても、Saven が同梱する保持ルールが適用されます。
iOS では Saven は署名設定や Keychain Sharing を変更しません。配布済みアプリの署名構成を変更する場合は、
旧版が保存した鍵のアクセスグループを新版でも利用できることを確認してください。

## 保存セッション

起動時の読み込み、プレイ中の保存、失敗時の対応は [セーブデータの読み込み・保存フロー](save-recovery.md) に図でまとめています。

`SaveSession<T>` をゲーム側で生成し、保存ストアと、ゲーム状態を1つの保存用クラスに
まとめる関数を渡します。生成したインスタンスは既存のマネージャーで保持したり、
SMCP の Others 層で注入したりできます。

```csharp
var session = new SaveSession<GameSaveData>(store, CaptureSnapshot);
session.BeforeSave += PrepareGameState;
session.SaveCompleted += OnSaveCompleted;

var (status, data) = session.Initialize();
ApplySaveData(data ?? new GameSaveData { level = 1 });

// ゲーム側で決めた保存タイミングに呼びます。
session.Save();
```

`Initialize()` は初回の結果として、データなし、通常の読み込み、バックアップ復旧、一時ファイルからの復旧（`RecoveredFromTemporary`）を返します。
同じインスタンスで再度呼ぶとその結果を返します。読み込みに失敗した場合は例外が伝わり、
初期化に成功するまで保存できません。

起動時にセーブを読み込めず、自動復旧もできない場合、**Saven Default** で Dialog Presenter を設定して
`await SavenManager.InitializeAsync()` を呼ぶと、「再試行」と「最初から始める」を表示します。
再試行はアプリ内で同じセーブの読み込みをやり直します。最初から始める場合は、元のファイルを
保存先の `CorruptSaves/<ID>/` に退避し、対象モデルの初期データを保存してから初期化を完了します。
その結果は `GetState<T>().LoadStatus` の `DefaultedAfterInvalidData` で確認できます。
退避や初期データの保存に失敗した場合は、初期化を失敗として呼び出し側に伝えます。

同期の `Initialize()`、または Dialog Presenter を設定せずに呼ぶ `SavenManager.InitializeAsync()` は、
読み込みに失敗すると例外を返します。起動時に選択画面を出す場合は、ゲーム画面の有効化や
DI コンテナへのセーブ登録より先に、非同期の初期化を待ってください。
独自の画面を使う場合は `SavenService.InitializeAsync(startOver)`、または直接使う
`SaveSession<T>` の `InitializeWithRecoveryAsync(createDefault, startOver)` で選択を渡せます。
`startOver` は「最初から始める」で `true`、「再試行」で `false` を返します。

`Save()` は `BeforeSave` の後にスナップショットを1回取得します。
`SaveCompleted` には保存成功なら `true`、保存失敗なら `false` が渡ります。
失敗の例外は呼び出し側にも伝わります。通知中に同じセッションの保存を再度呼ぶと例外になります。

### ダイアログの RTL 表示

Unity Editor で **Window → Saven → Settings** を開き、**Dialogs** セクションで設定します。
標準 **Dialog Texts** にはアラビア語とヘブライ語の翻訳が含まれています。
Saven の復旧ダイアログを使う場合は、**Recovery Dialog Mode** を **Saven Default** にします。
以下の設定で RTL 表示を有効にできます。整形器を起動コードで登録する必要はありません。

#### Canvas Prefab（uGUI）

1. **Dialogs → Dialog Presenter** で **Canvas Prefab** を選びます。
2. Unity の Package Manager で **+ → Install package from git URL…** を選び、次の URL を追加します。Saven の整形器は RTLTMPro 4.0.0 以降で利用できます。[RTLTMPro のインストール手順](https://github.com/hk1ll3r/RTLTMPro#installation)

   ```text
   https://github.com/hk1ll3r/RTLTMPro.git?path=/UPMPackage
   ```

3. **Saven Settings → Dialogs** に戻り、**RTL Text Shaper** のプルダウンで **RTLTMPro** を選びます。

プルダウンが **None** で、コードからの登録もない場合、標準 Canvas はアラビア語・ヘブライ語のダイアログを英語で表示します。

#### UI Toolkit Prefab

1. **Dialogs → Dialog Presenter** で **UI Toolkit Prefab** を選びます。
2. Saven Settings に警告が出ている場合は、**Open UI Toolkit Project Settings** を押します。**Edit → Project Settings → UI Toolkit** からも同じ画面を開けます。
3. **Enable Advanced Text Generator** をオンにします。[Unity マニュアル](https://docs.unity.com/en-us/engine/6000.0/manual/uitoolkits/uielements/uie-work-with-text/uie-advanced-text-generator)

Saven はアラビア語・ヘブライ語のダイアログに右から左の表示方向と Advanced Text Generator を設定します。
プロジェクトで Advanced Text Generator がオフの場合は英語で表示します。Player ではビルド時の設定が使われます。
UI Toolkit では Unity 組み込みの整形機能を使うため、RTLTMPro の追加は不要です。
フォントを変更する場合は、対象言語の文字を含む動的フォントアセットを使います。

#### Settings の選択を確認する

Package Manager の **Saven → Samples** から **Dialog Test** をインポートします。`DialogTest.unity` を開いて Play Mode に入り、言語に **Arabic** または **Hebrew** を選んで **Use Saven Settings** を押すと、設定した Presenter でプレビューできます。

#### Canvas で独自の整形器を使う

`ISavenRtlTextShaper` を実装したクラスは、`[Serializable]` と引数なしの public コンストラクターがあり、Player 向けにコンパイルされる場合に **RTL Text Shaper** の一覧に表示されます。
起動コードで選択を上書きする場合は、`SavenManager.InitializeAsync()` の前に `SavenManager.Register(shaper)` を呼びます。

### 空き容量が不足したとき

`SavenManager` が端末の保存容量不足を検出すると、書き込む予定だったセーブをメモリに保持し、
既定の設定ではゲーム内の時間を停止します。**Saven Default** で Dialog Presenter が設定されていれば「再試行」を表示します。
アプリを終了せずに容量を空けて戻ると、自動でもう一度保存を試みます。保存が成功すると、
エラー発生前の時間倍率に戻ります。再試行では保持していたデータを書き込み、`BeforeSave` は再実行しません。

時間倍率の影響を受けない入力やゲーム処理は、ゲーム側で `SavenManager.IsStorageSaveBlocked` が
`true` の間は停止してください。ゲーム独自の画面からは `SavenManager.RetryPendingStorageSavesAsync()` を呼べます。
OS がアプリを終了すると、メモリに保持していた未保存データは失われます。
`SaveSession<T>` を直接使う場合は、`SavenStorageFullException` を受け取ったゲーム側が一時停止と復帰を管理します。

### 通常の保存先に書き込めなかったとき

セーブ本体の差し替えが失敗すると、Saven は書き込み済みの一時ファイルを検証し、
元のセーブをバックアップ候補に移したうえで新しい本体を公開します。
通常の保存先に書けなければ、保存フォルダー内の `Recovery/` で同じ進行の保存を試みます。
退避先への書き込みと検証が完了すると、それ以降の読み込みと保存にはそのファイルを使います。
この切り替えはアプリを起動し直しても有効です。いずれかの書き込みに成功した場合は、
`SavenManager` はダイアログを表示しません。
同じストレージの空き容量不足には、上記の容量不足の案内を使います。

書き込める保存先がないときは、`SavenManager` が書き込み予定のデータをメモリに保持し、
プレイを一時停止して「再試行」を表示します。再試行にも失敗すると「保存せずに続ける」を選べます。
Saven の画面で操作するには、**Saven Default** で Dialog Presenter を設定します。
選んだ場合はプレイが再開し、その後の通常の保存は新しい進行で試みます。
保存に成功する前に OS がアプリを終了すると、未保存の進行は失われます。

`SaveSession<T>` を直接使う場合は、ゲーム側で復帰を処理します。`HasPendingStorageSave` が
`true` のときに `RetryPendingStorageSaveAsync()` を呼ぶと、保持中のデータを再試行します。

### ゲーム側で復旧画面を出す

**Window → Saven → Settings → Dialogs → Recovery Dialog Mode** を **Game Managed** にすると、
読み込み・書き込みの復旧画面をゲーム側で表示できます。起動時の空き容量案内は **Startup Space Warning** で個別に切り替えます。

**起動時の読み込み**では、モデル登録後に `InitializeAsyncWithRecovery` を使います。
自動復旧できないと、コールバックに読み込みエラーが渡ります。ゲームの選択画面から
`SavenLoadRecoveryAction.Retry` または `SavenLoadRecoveryAction.StartOver` を返します。
後者は元のセーブを別の場所に残したうえで、初期データを保存します。

```csharp
// ShowLoadRecoveryAsync は独自の画面を表示し、プレイヤーの選択を返す関数。
await SavenManager.InitializeAsyncWithRecovery(ShowLoadRecoveryAsync);
```

**プレイ中の書き込み**では、Unity のメインスレッドで次の状態と操作を使います。

- `IsStorageSaveBlocked` が `true` の間は復旧画面を表示します。理由は `PendingStorageSaveError` で取得できます。容量不足は `SavenStorageFullException` です。
- **再試行**では `await SavenManager.RetryPendingStorageSavesAsync()` を呼び、失敗時の例外を処理します。アプリ復帰時の自動再試行も動作するため、`IsStorageSaveBlocked` が `false` になったら復旧画面を閉じます。
- `CanContinueWithoutSaving` が `true` になったら **保存せずに続ける** を表示できます。選ばれたら `TryContinueWithoutSaving()` を呼びます。進行はメモリに残り、次の通常の保存で最新の進行を書き込みます。

### Android・iOS実機での再試行テスト（自動退避の追加前）

2026年12月5日に、Unity 6.3.29f1のARM64・IL2CPPテストアプリで確認しました。

| 端末 | 検証した場面 | 結果 |
| --- | --- | --- |
| Pixel 3a（Android 12） | 読み取り専用の一時ファイルで書き込みを拒否。画面点灯時も拒否を維持し、認証前に書き込み権限を戻す | 点灯時にUnityが復帰を通知し、保存の再試行は失敗。認証解除でアプリにフォーカスが戻ると、休止時保存をオフにした状態で保持データの保存に成功。保存値は10から20になり、ダイアログは表示されなかった |
| iPhone SE（第2世代、iOS 26.7） | 読み取り専用の一時ファイルで書き込みを拒否。画面点灯時も拒否を維持し、認証後にテストアプリ内で書き込み権限を戻す | 点灯したロック画面では保存は発生せず、認証解除後のアプリ復帰で保持データの保存に成功。保存値は10から20になり、ダイアログは表示されなかった |
| Pixel 3a（Android 12） | Androidのプロキシファイル記述子で `ENOSPC` を発生させ、テストアプリの保存処理に渡す | 旧セーブ10を保持したままダイアログを表示して停止。アプリ復帰後、保持した進行40を保存して停止を解除した |
| iPhone SE（第2世代、iOS 26.7） | テストアプリの書き込み処理に `ENOSPC` 相当の例外を注入 | 旧セーブ10を保持したままダイアログを表示して停止。ホーム画面からアプリに戻ると、保持した進行40を保存して停止を解除した |

両端末とも、復帰時に保持した書き込みデータを使い、ゲーム状態を再取得せずに保存できました。
容量不足テストは、テストファイルの書き込みに発生させたエラーからの復帰を検証したものです。

### Android・iOS実機での自動退避テスト

2026年12月5日に、Pixel 3a（Android 12）とiPhone SE（第2世代、iOS 26.7）の
ARM64・IL2CPPテストアプリで確認しました。

| 場面 | 両端末で確認した結果 |
| --- | --- |
| 既存のバックアップ位置にディレクトリがあり、通常の差し替えが失敗する | 旧セーブをバックアップ候補に移して、通常の保存先に進行15を保存できた |
| 通常の一時ファイルが読み取り専用 | `Recovery/` に進行20を保存できた。アプリを終了して起動し直すと進行20が読み込まれ、その後の進行21も同じ退避先に保存された |
| 通常の保存先と退避先の一時ファイルがともに読み取り専用 | 旧セーブ10を保持して停止し、再試行の失敗後も停止が継続した。「保存せずに続ける」を選ぶと、未保存の進行30で再開した。書き込み権限を戻すと、その後の進行35を保存できた |
| テストアプリが容量不足エラーを発生させる | 容量不足を表示して停止し、再試行で保持した進行40を保存してから再開した。Androidはアプリ復帰、iOSは「再試行」の操作で確認した |

## プレイ中の自動保存

### `SavenManager` を使う場合

**Window → Saven → Settings → Auto Save → Save Interval** を設定すると、初期化後のプレイ中に
指定間隔で登録済みデータをまとめて保存します。既定は **Off** です。

### `SaveSession<T>` を直接使う場合

Unity のプレイ中は、ゲームスレッドで自動セーブ用スナップショットの取得、シリアライズ、必要に応じた暗号化を行い、
ファイルの書き込み・フラッシュ・差し替えをワーカーで実行します。
`UpdateAutoSave` のタスクは書き込みと完了通知の後に完了します。WebGL Player では同期で書き込みます。

**Window → Saven → Settings → Auto Save → Save Interval** で Off（初期値）、30 sec、1 min、2 min から選択します。
ゲーム側では設定値をセッションに渡し、初期データを反映してから変更通知と更新を始めます。

```csharp
var session = new SaveSession<GameSaveData>(store, CaptureSnapshot, settings.AutoSaveInterval);
```

- ゲーム状態を変更したら、メインスレッドで `session.MarkDirty()` を呼びます。
- `Update` から `await session.UpdateAutoSave(Time.unscaledDeltaTime)` を呼び、失敗の例外を処理します。
  最初の変更から間隔に達するまで待ち、以降の変更で待ち時間を延長しません。失敗した場合は未保存の変更を保持し、次の間隔で再試行します。
- 手動で保存する場合は、同じスレッドで `await session.RequestSaveAsync()` を呼びます。
  書き込みが進行中なら、以降の要求を次の1回にまとめ、その保存が完了した時点でタスクが完了します。
  例外はタスクから伝わります。保存イベント内から完了を同期的に待つことはできません。
- `RequestSaveAsync()` による手動保存の書き込みは同期です。タスクは要求がまとめられた場合にも、その保存結果を待てるようにします。
  既存の同期 `Save()` を保存イベント内から再度呼んだ場合は従来どおり例外になります。

プレイ中の自動保存と休止時の保存は別設定です。休止時保存は、プレイ中の自動保存が Off でも利用できます。

## バックグラウンド移行時の自動保存

### `SavenManager` を使う場合

Unity Editor の **Window → Saven → Settings → Auto Save → Save On Pause** は、既定でオンです。
オンの場合、Saven の初期化後にアプリがバックグラウンドへ移行すると、登録済みのデータを自動保存します。
プロジェクト全体で休止時の自動保存を止めるには、このチェックを外します。

コードから `SavenManager.SaveOnPause` に代入すると、その実行中は設定を上書きできます。

```csharp
SavenManager.SaveOnPause = false;
```

再びオンにするには `true` を設定します。この設定はプレイ中の定期自動保存や手動保存とは独立しています。

### `SaveSession<T>` を直接使う場合

ゲーム側の `MonoBehaviour` で、初期化とデータ反映を済ませた `SaveSession<T>` を
`new SaveOnPause<T>(session)` に渡します。同じインスタンスに Unity の
`OnApplicationPause(bool paused)` を転送します。

```csharp
void OnApplicationPause(bool paused)
{
    if (_saveOnPause == null)
        return;

    try
    {
        _saveOnPause.HandlePause(paused);
    }
    catch (Exception error)
    {
        Debug.LogException(error);
    }
}
```

バックグラウンドへの移行ごとに1回保存し、復帰時に次の移行を受け付けます。
一時的に自動保存を止めるには `Enabled` を `false` にします。
保存は同期で、セッションの保存前後の通知と例外は手動保存と同じように扱えます。
アプリの強制終了時にコールバックを受け取れない場合に備え、重要な進行はその場で保存します。
