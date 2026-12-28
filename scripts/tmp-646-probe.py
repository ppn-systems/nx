# TEMPORARY (prompt 646): the protector as released, with one log line about the key (class names and flags only).
p = "app/Nx.Android/Security/AndroidKeystoreSecretProtector.cs"
s = open(p, encoding="utf-8").read()
old = "            return store.ContainsAlias(KeyAlias) ? store.GetKey(KeyAlias, null) as ISecretKey : null;\n"
new = """            bool alias = store.ContainsAlias(KeyAlias);
            Java.Lang.Object? key = alias ? store.GetKey(KeyAlias, null) as Java.Lang.Object : null;
            _ = global::Android.Util.Log.Info("NXPROBE", $"alias={alias} key={key is not null} java={key?.Class.Name} net={key?.GetType().Name} asSecretKeyNull={key as object is not ISecretKey} javaCast={(key is null ? "-" : global::Android.Runtime.Extensions.JavaCast<ISecretKey>(key) is null ? "null" : "ok")}");
            return alias ? store.GetKey(KeyAlias, null) as ISecretKey : null;
"""
assert old in s
open(p, "w", encoding="utf-8").write(s.replace(old, new))
