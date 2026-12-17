namespace Nova;

/// <summary>
/// Блокировка рекламы и трекеров. Работает в три слоя:
/// 1) запросы к известным рекламным сетям и рекламные адреса не отправляются вообще;
/// 2) на странице прячутся рекламные блоки;
/// 3) на YouTube из ответов сервера вырезаются рекламные вставки, а то, что всё же прошло, мгновенно пропускается.
/// Сайты со временем меняют защиту от блокировщиков, поэтому на отдельных страницах реклама иногда всё же проскакивает.
/// </summary>
internal static class AdBlock
{
    private static readonly HashSet<string> Domains = new(StringComparer.OrdinalIgnoreCase)
    {
        // Google, Meta, Microsoft, Amazon
        "doubleclick.net", "googlesyndication.com", "google-analytics.com", "googletagmanager.com", "googletagservices.com",
        "adservice.google.com", "googleadservices.com", "pagead2.googlesyndication.com", "connect.facebook.net",
        "bat.bing.com", "clarity.ms", "amazon-adsystem.com",
        // Рекламные биржи и сети
        "adnxs.com", "rubiconproject.com", "pubmatic.com", "openx.net", "advertising.com", "yieldmo.com", "smaato.net",
        "criteo.com", "criteo.net", "taboola.com", "outbrain.com", "mgid.com", "revcontent.com", "zemanta.com",
        "adform.net", "smartadserver.com", "casalemedia.com", "indexww.com", "bidswitch.net", "3lift.com", "sharethrough.com",
        "teads.tv", "adition.com", "media.net", "adsrvr.org", "moatads.com", "adsafeprotected.com", "doubleverify.com",
        "propellerads.com", "popads.net", "exoclick.com", "juicyads.com", "trafficjunky.net", "adcolony.com", "ads.yahoo.com",
        // Аналитика и слежка
        "scorecardresearch.com", "quantserve.com", "hotjar.com", "mixpanel.com", "segment.io", "segment.com", "amplitude.com",
        "fullstory.com", "analytics.twitter.com", "ads.twitter.com", "analytics.yahoo.com",
        // Россия и СНГ
        "mc.yandex.ru", "mc.yandex.com", "an.yandex.ru", "yabs.yandex.ru", "awaps.yandex.net", "adfox.ru", "adfox.yandex.ru",
        "yandexadexchange.net", "counter.yadro.ru", "top-fwz1.mail.ru", "top.mail.ru", "ad.mail.ru", "adriver.ru", "tns-counter.ru"
    };

    public static bool ShouldBlock(Uri uri)
    {
        if (IsBlockedHost(uri.Host)) return true;

        var path = uri.AbsolutePath;
        var host = uri.Host;

        // Рекламные адреса на «обычных» доменах
        if (path.Contains("/pagead/", StringComparison.OrdinalIgnoreCase)) return true;

        if (host.EndsWith("youtube.com", StringComparison.OrdinalIgnoreCase) || host.EndsWith("youtube-nocookie.com", StringComparison.OrdinalIgnoreCase))
        {
            if (path.StartsWith("/api/stats/ads", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/ptracking", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/get_midroll", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/api/stats/atr", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool IsBlockedHost(string host)
    {
        while (host.Length > 0)
        {
            if (Domains.Contains(host)) return true;
            var dot = host.IndexOf('.');
            if (dot < 0) return false;
            host = host[(dot + 1)..];
        }
        return false;
    }

    /// <summary>Скрипт для каждой страницы и каждого фрейма: прячет рекламу и убирает рекламные вставки YouTube.</summary>
    public const string Script = @"
(function(){
  if (window.__novaAdBlock) return;
  window.__novaAdBlock = true;

  var host = location.hostname;
  var isYouTube = /(^|\.)youtube\.com$/.test(host) || /(^|\.)youtube-nocookie\.com$/.test(host);

  // ---- Скрываем рекламные блоки ----
  var css = 'ins.adsbygoogle,.adsbygoogle,[id^=""div-gpt-ad""],[id^=""google_ads""],[data-ad-slot],[data-google-query-id],' +
            'iframe[src*=""doubleclick.net""],iframe[src*=""googlesyndication.com""],iframe[id^=""google_ads""]{display:none !important}';
  if (isYouTube) {
    css += ',#masthead-ad,#player-ads,#panels ytd-ads-engagement-panel-content-renderer,ytd-ad-slot-renderer,ytd-in-feed-ad-layout-renderer,' +
           'ytd-display-ad-renderer,ytd-promoted-sparkles-web-renderer,ytd-promoted-video-renderer,ytd-banner-promo-renderer,' +
           'ytd-statement-banner-renderer,ytd-companion-slot-renderer,ytd-action-companion-ad-renderer,ytd-primetime-promo-renderer,' +
           'ytd-merch-shelf-renderer,.ytd-player-legacy-desktop-watch-ads-renderer,.ytp-ad-overlay-container,.ytp-ad-image-overlay,' +
           '.ytp-ad-text-overlay,.video-ads.ytp-ad-module{display:none !important}';
  }
  var addStyle = function(){
    var root = document.head || document.documentElement;
    if (!root) return false;
    var style = document.createElement('style');
    style.textContent = css;
    root.appendChild(style);
    return true;
  };
  if (!addStyle()) {
    var wait = new MutationObserver(function(){ if (addStyle()) wait.disconnect(); });
    wait.observe(document, { childList: true, subtree: true });
  }

  if (!isYouTube) return;

  // ---- YouTube: вырезаем рекламу из ответов сервера ----
  var keys = ['adPlacements','playerAds','adSlots','adBreakHeartbeatParams'];
  var strip = function(o){
    if (o && typeof o === 'object') {
      for (var i = 0; i < keys.length; i++) { if (keys[i] in o) { try { delete o[keys[i]]; } catch(e) {} } }
      if (o.playerResponse) strip(o.playerResponse);
      if (o.response && o.response.playerResponse) strip(o.response.playerResponse);
    }
    return o;
  };

  try {
    var parse = JSON.parse;
    JSON.parse = function(){ return strip(parse.apply(this, arguments)); };
  } catch(e) {}

  try {
    var json = Response.prototype.json;
    Response.prototype.json = function(){ return json.apply(this, arguments).then(strip); };
  } catch(e) {}

  try {
    var initial;
    Object.defineProperty(window, 'ytInitialPlayerResponse', {
      configurable: true,
      get: function(){ return initial; },
      set: function(v){ initial = strip(v); }
    });
  } catch(e) {}

  // ---- Если реклама всё же началась: мгновенно пропускаем ----
  var inAd = false, savedMuted = false, savedRate = 1;
  setInterval(function(){
    var player = document.querySelector('.html5-video-player');
    if (!player) return;
    var video = player.querySelector('video.html5-main-video') || player.querySelector('video');
    var showing = player.classList.contains('ad-showing');

    if (showing && video) {
      if (!inAd) { inAd = true; savedMuted = video.muted; savedRate = video.playbackRate || 1; }
      try {
        video.muted = true;
        video.playbackRate = 16;
        if (isFinite(video.duration) && video.duration > 0) video.currentTime = video.duration;
      } catch(e) {}
    } else if (inAd && video) {
      inAd = false;
      try { video.muted = savedMuted; video.playbackRate = savedRate; } catch(e) {}
    }

    var skip = document.querySelector('.ytp-skip-ad-button,.ytp-ad-skip-button,.ytp-ad-skip-button-modern,.ytp-ad-skip-button-container button');
    if (skip) skip.click();
    var close = document.querySelector('.ytp-ad-overlay-close-button');
    if (close) close.click();
  }, 250);
})();";
}
