---
description: Enforce querying xd://fewshot-patterns during Rust tasks
scope: [thinking]
condition: '^(?![^]*(?:\bdef\s+[A-Za-z_]\w*\s*\(|\bfrom\s+[\w.]+\s+import\s|\b__init__\b|\bself\.\w+|\bexport\s+(?:default|const|function|class|interface|type|async)\b|\b(?:as\s+const|satisfies\s+[A-Z]|keyof\s+[A-Z])|\b(?:public|internal|private|protected)\s+(?:sealed\s+|partial\s+|static\s+|abstract\s+)*(?:class|record|struct|enum)\b|\brecord\s+(?:struct\s+)?[A-Z]\w*|\busing\s+System\b|\bnamespace\s+[A-Z][\w.]*\s*[;{]|\b(?:string|bool|double|decimal|int)\[\]|\b(?:Task|ValueTask|IEnumerable|IAsyncEnumerable|ILogger|IServiceCollection|DbContext|CancellationToken)<|\b(?:Promise|Record|Partial|Readonly|Required)\b|\bclass\s+[A-Za-z_]\w*\s*:\s*[A-Z]|\binterface\s+[A-Z]\w*))(?=[\s\S]{150,})(?:[\s\S]*?(?:\b(?:pub|fn|let|mut|self|Self|use|mod|struct|enum|impl|trait|async|await|where|type|dyn|const|static|unsafe|extern|ref|move|match|if|else|for|while|loop|break|continue|return|crate|super)\b|\b(?:Vec|HashMap|String|str|Box|Rc|Arc|Option|Result|Some|None|Ok|Err|VecDeque|BTreeMap|HashSet|RwLock|Mutex|Cell|RefCell|Cow|Pin|Weak|PhantomData|Any|TypeId|TypeId|fmt|Display|Debug|Serialize|Deserialize|serde)\b|\b(?:\[\]\s*\|\s*\{|\b\w+\s*<\s*[\w<>,\s]+>\s*\|\s*\{)))(?=\s*$|\s*\/\/))'
---
Rust code implementation or analysis detected.

If you are working on Rust project, remember to use `xd://fewshot-patterns`. Write json to it with keywords to fetch established Rust architecture patterns and conventions before completing the response. Include "rust" keyword
