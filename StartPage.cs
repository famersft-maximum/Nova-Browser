using System.IO;
using System.Net;
using System.Windows;

namespace Nova;

/// <summary>Собственная стартовая страница Nova: логотип с названием и строка поиска.</summary>
internal static class StartPage
{
    private static string? _logo;

    private static string LogoBase64()
    {
        if (_logo != null) return _logo;
        try
        {
            var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/logo.png"))!.Stream;
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            _logo = Convert.ToBase64String(memory.ToArray());
        }
        catch
        {
            _logo = "";
        }
        return _logo;
    }

    public static string Html()
    {
        var engine = SearchEngines.Current;
        return Template
            .Replace("%LOGO%", LogoBase64())
            .Replace("%ACTION%", WebUtility.HtmlEncode(engine.Action))
            .Replace("%PARAM%", WebUtility.HtmlEncode(engine.Param))
            .Replace("%ENGINE%", WebUtility.HtmlEncode(engine.Name));
    }

    private const string Template = """
<!doctype html>
<html lang="ru">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>Новая вкладка</title>
<style>
  :root { --ease: cubic-bezier(.16, 1, .3, 1); }
  * { box-sizing: border-box; }
  html, body { height: 100%; margin: 0; }
  body {
    background: #151517;
    color: #ececf0;
    font-family: 'Segoe UI Variable Text', 'Segoe UI', system-ui, sans-serif;
    display: flex; align-items: center; justify-content: center; flex-direction: column;
    overflow: hidden; user-select: none;
    animation: page-in .6s var(--ease) both;
  }

  /* Мягкий фон: два больших размытых пятна медленно плывут (только transform: без нагрузки на процессор) */
  .glow { position: fixed; border-radius: 50%; filter: blur(90px); pointer-events: none; will-change: transform; }
  .glow.a { width: 620px; height: 620px; left: 50%; top: 26%; margin: -310px 0 0 -420px; background: #3a3a42; opacity: .55; animation: drift-a 26s ease-in-out infinite alternate; }
  .glow.b { width: 520px; height: 520px; left: 50%; top: 40%; margin: -260px 0 0 -40px; background: #2b2b33; opacity: .7; animation: drift-b 32s ease-in-out infinite alternate; }

  .brand { position: relative; display: flex; align-items: center; gap: 24px; margin-bottom: 42px; animation: rise 1s var(--ease) both; }
  .brand img {
    width: 92px; height: 92px; border-radius: 23px; box-shadow: 0 18px 48px rgba(0,0,0,.55);
    animation: float 7s ease-in-out 1.2s infinite; will-change: transform;
  }
  .brand h1 {
    font-size: 74px; font-weight: 600; letter-spacing: -2px; margin: 0;
    background: linear-gradient(180deg, #f8f8fa, #8e8e98);
    -webkit-background-clip: text; background-clip: text; color: transparent;
  }

  form { position: relative; width: min(660px, 86vw); animation: rise 1s .14s var(--ease) both; }
  .box {
    display: flex; align-items: center; gap: 14px; height: 60px; padding: 0 24px; border-radius: 30px;
    background: rgba(42,42,47,.86); border: 1px solid #3e3e45; backdrop-filter: blur(10px);
    transition: transform .5s var(--ease), border-color .35s var(--ease), background .35s var(--ease), box-shadow .5s var(--ease);
  }
  .box:hover { border-color: #55555e; background: rgba(48,48,54,.9); }
  .box:focus-within { transform: scale(1.015); border-color: #7a7a86; background: rgba(52,52,59,.95); box-shadow: 0 16px 48px rgba(0,0,0,.5); }
  svg { flex: none; opacity: .6; transition: opacity .35s var(--ease), transform .5s var(--ease); }
  .box:focus-within svg { opacity: 1; transform: scale(1.08); }
  input { flex: 1; min-width: 0; background: transparent; border: 0; outline: 0; color: #f4f4f7; font-size: 17px; font-family: inherit; caret-color: #d8d8e0; user-select: text; }
  input::placeholder { color: #8b8b95; transition: opacity .3s; }
  input:focus::placeholder { opacity: .55; }
  .hint { margin-top: 20px; text-align: center; font-size: 13px; color: #787883; animation: rise 1s .28s var(--ease) both; }

  @keyframes page-in { from { opacity: 0; } to { opacity: 1; } }
  @keyframes rise {
    from { opacity: 0; transform: translateY(22px) scale(.985); filter: blur(8px); }
    to   { opacity: 1; transform: none; filter: blur(0); }
  }
  @keyframes float { 0%, 100% { transform: translateY(0); } 50% { transform: translateY(-5px); } }
  @keyframes drift-a { from { transform: translate(0, 0); } to { transform: translate(90px, 40px); } }
  @keyframes drift-b { from { transform: translate(0, 0); } to { transform: translate(-80px, -30px); } }
  @media (prefers-reduced-motion: reduce) { * { animation: none !important; transition: none !important; } }
</style>
</head>
<body>
  <div class="glow a"></div>
  <div class="glow b"></div>
  <div class="brand"><img src="data:image/png;base64,%LOGO%" alt=""><h1>Nova</h1></div>
  <form id="f" action="%ACTION%" method="get">
    <div class="box">
      <svg width="20" height="20" viewBox="0 0 20 20" fill="none" stroke="#d6d6dc" stroke-width="1.8" stroke-linecap="round"><circle cx="9" cy="9" r="6"/><path d="M13.5 13.5 L17.5 17.5"/></svg>
      <input id="q" name="%PARAM%" autocomplete="off" autofocus placeholder="Поиск в %ENGINE% или адрес сайта">
    </div>
    <div class="hint">Введи запрос, и результаты откроются в %ENGINE%</div>
  </form>
<script>
  var form = document.getElementById('f');
  var input = document.getElementById('q');
  form.addEventListener('submit', function (e) {
    var v = input.value.trim();
    if (!v) { e.preventDefault(); return; }
    if (/^https?:\/\//i.test(v)) { e.preventDefault(); location.href = v; return; }
    if (!/\s/.test(v) && /^[\w-]+(\.[\w-]+)+(\/.*)?$/.test(v)) { e.preventDefault(); location.href = 'https://' + v; }
  });
  input.focus();
</script>
</body>
</html>
""";
}
