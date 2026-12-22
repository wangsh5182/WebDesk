using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace WebDesktop
{
    internal sealed class SearchEngine
    {
        internal readonly Guid Id;
        internal readonly string Name;
        internal readonly Uri Home;
        internal readonly bool Enabled;

        internal SearchEngine(Guid id, string name, Uri home, bool enabled)
        {
            Id = id;
            Name = name;
            Home = home;
            Enabled = enabled;
        }
    }

    internal sealed class SearchEngines
    {
        internal readonly ReadOnlyCollection<SearchEngine> Items;
        internal readonly SearchEngine Default;
        internal readonly SearchEngine Current;

        internal SearchEngines(IEnumerable<SearchEngine> items, Guid defaultId, Guid currentId)
        {
            Items = new List<SearchEngine>(items).AsReadOnly();
            Default = EnabledEngine(defaultId) ?? Items.First(engine => engine.Enabled);
            Current = EnabledEngine(currentId) ?? Default;
        }

        internal static SearchEngines Initial()
        {
            var items = new List<SearchEngine> {
                new SearchEngine(Guid.NewGuid(), "百度", new Uri("https://www.baidu.com/"), true),
                new SearchEngine(Guid.NewGuid(), "Google", new Uri("https://www.google.com/"), true),
                new SearchEngine(Guid.NewGuid(), "Bing", new Uri("https://www.bing.com/"), false),
                new SearchEngine(Guid.NewGuid(), "搜狗", new Uri("https://www.sogou.com/"), false),
                new SearchEngine(Guid.NewGuid(), "360", new Uri("https://www.so.com/"), false)
            };
            items.AddRange(AdditionalBuiltIns());
            return new SearchEngines(items, items[0].Id, items[0].Id);
        }

        internal static SearchEngines InitialAi()
        {
            var items = new[] {
                new SearchEngine(Guid.NewGuid(), "DeepSeek", new Uri("https://chat.deepseek.com/"), true),
                new SearchEngine(Guid.NewGuid(), "千问", new Uri("https://www.qianwen.com/"), true),
                new SearchEngine(Guid.NewGuid(), "豆包", new Uri("https://www.doubao.com/chat/"), true),
                new SearchEngine(Guid.NewGuid(), "元宝", new Uri("https://yuanbao.tencent.com/chat/"), false),
                new SearchEngine(Guid.NewGuid(), "智谱", new Uri("https://chatglm.cn/"), false),
                new SearchEngine(Guid.NewGuid(), "讯飞星火", new Uri("https://xinghuo.xfyun.cn/desk"), false),
                new SearchEngine(Guid.NewGuid(), "KIMI", new Uri("https://www.kimi.com/"), false),
                new SearchEngine(Guid.NewGuid(), "文心一言", new Uri("https://wenxin.baidu.com/"), false),
                new SearchEngine(Guid.NewGuid(), "即梦", new Uri("https://jimeng.jianying.com/ai-tool/home/"), false),
                new SearchEngine(Guid.NewGuid(), "海螺", new Uri("https://hailuoai.com/"), false),
                new SearchEngine(Guid.NewGuid(), "ChatGPT", new Uri("https://chatgpt.com/"), true),
                new SearchEngine(Guid.NewGuid(), "Gemini", new Uri("https://gemini.google.com/app"), false),
                new SearchEngine(Guid.NewGuid(), "Claude", new Uri("https://claude.ai/new"), false)
            };
            return new SearchEngines(items, items[0].Id, items[0].Id);
        }

        internal static IEnumerable<SearchEngine> AdditionalBuiltIns()
        {
            yield return new SearchEngine(Guid.NewGuid(), "Yahoo", new Uri("https://search.yahoo.com/"), false);
            yield return new SearchEngine(Guid.NewGuid(), "bilibili", new Uri("https://www.bilibili.com/"), false);
        }

        internal SearchEngine Find(Guid id)
        {
            return Items.FirstOrDefault(engine => engine.Id == id);
        }

        private SearchEngine EnabledEngine(Guid id)
        {
            return Items.FirstOrDefault(engine => engine.Id == id && engine.Enabled);
        }

        internal SearchEngines MoveCurrent(int direction)
        {
            var enabled = Items.Where(engine => engine.Enabled).ToList();
            int index = enabled.IndexOf(Current);
            SearchEngine next = enabled[(index + direction + enabled.Count) % enabled.Count];
            return next == Current ? this : new SearchEngines(Items, Default.Id, next.Id);
        }

        internal SearchEngines SetDefault(Guid id)
        {
            return id != Default.Id && EnabledEngine(id) != null
                ? new SearchEngines(Items, id, Current.Id) : this;
        }

        internal SearchEngines SetEnabled(Guid id, bool enabled)
        {
            SearchEngine engine = Find(id);
            if (engine == null || id == Default.Id || engine.Enabled == enabled) return this;
            return Update(new SearchEngine(id, engine.Name, engine.Home, enabled));
        }

        internal SearchEngines Remove(Guid id)
        {
            return id != Default.Id && Find(id) != null
                ? new SearchEngines(Items.Where(engine => engine.Id != id), Default.Id, Current.Id) : this;
        }

        internal SearchEngines Update(SearchEngine engine)
        {
            var items = new List<SearchEngine>(Items);
            int index = items.FindIndex(item => item.Id == engine.Id);
            if (engine.Id == Default.Id && !engine.Enabled) return this;
            if (index < 0) items.Add(engine);
            else items[index] = engine;
            return new SearchEngines(items, Default.Id, Current.Id);
        }
    }
}
