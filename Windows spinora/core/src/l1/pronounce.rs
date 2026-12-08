use pinyin::ToPinyin;

pub fn detect_cantonese_song(lines: &[String]) -> bool {
    const YUE_MARKERS: &[char] = &[
        '嘅', '咗', '啲', '佢', '喺', '唔', '嚟', '嘢', '咁', '冇', '係', '邊', '咩', '呢', '㗎', '喎',
        '嗰', '諗', '睇', '搵', '講', '聽', '仲', '喺', '噃', '啦',
    ];
    let mut hits = 0usize;
    for line in lines {
        for ch in line.chars() {
            if YUE_MARKERS.contains(&ch) {
                hits += 1;
                if hits >= 2 {
                    return true;
                }
            }
        }
    }
    false
}

pub fn detect_line_lang(text: &str, song_is_cantonese: bool) -> &'static str {
    let mut has_hiragana_katakana = false;
    let mut has_hangul = false;
    let mut has_cyrillic = false;
    let mut has_cjk = false;
    let mut has_latin = false;
    let mut has_fr_diacritic = false;
    let mut has_es_diacritic = false;

    for ch in text.chars() {
        if ('\u{3040}'..='\u{30FF}').contains(&ch) {
            has_hiragana_katakana = true;
        } else if ('\u{AC00}'..='\u{D7AF}').contains(&ch) || ('\u{1100}'..='\u{11FF}').contains(&ch) {
            has_hangul = true;
        } else if ('\u{0400}'..='\u{04FF}').contains(&ch) {
            has_cyrillic = true;
        } else if ('\u{4E00}'..='\u{9FFF}').contains(&ch) {
            has_cjk = true;
        } else if ch.is_ascii_alphabetic() {
            has_latin = true;
        } else if matches!(ch, 'à' | 'â' | 'ç' | 'è' | 'é' | 'ê' | 'ë' | 'î' | 'ï' | 'ô' | 'ù' | 'û' | 'œ' | 'æ' | 'À' | 'É' | 'È' | 'Ê' | 'Ç') {
            has_fr_diacritic = true;
            has_latin = true;
        } else if matches!(ch, 'ñ' | 'á' | 'í' | 'ó' | 'ú' | 'ü' | '¿' | '¡' | 'Ñ' | 'Á' | 'Í' | 'Ó' | 'Ú') {
            has_es_diacritic = true;
            has_latin = true;
        }
    }

    if has_hiragana_katakana {
        return "ja";
    }
    if has_hangul {
        return "ko";
    }
    if has_cyrillic {
        return "ru";
    }
    if has_cjk {
        return if song_is_cantonese { "yue" } else { "zh" };
    }
    if has_es_diacritic && !has_fr_diacritic {
        return "es";
    }
    if has_fr_diacritic {
        return "fr";
    }
    if has_latin {
        let lower = format!(" {} ", text.to_lowercase());
        let fr_hits = [" je ", " tu ", " nous ", " vous ", " c'est ", " j'ai ", " dans ", " avec ", " pour ", " mon ", " amour "]
            .iter()
            .filter(|w| lower.contains(*w))
            .count();
        if fr_hits >= 2 {
            return "fr";
        }
        let es_hits = [" que ", " por ", " para ", " con ", " pero ", " mi ", " tu ", " amor ", " vida ", " noche "]
            .iter()
            .filter(|w| lower.contains(*w))
            .count();
        if es_hits >= 2 {
            return "es";
        }
        return "en";
    }
    "other"
}

pub fn generate_pronunciation(text: &str, lang: &str) -> String {
    match lang {
        "ko" => hangul_to_romanization(text),
        "ja" => japanese_kana_to_romaji(text),
        "ru" => cyrillic_to_latin(text),
        "zh" => mandarin_to_pinyin(text),
        "yue" => cantonese_to_jyutping(text),
        "fr" => french_to_phonetic(text),
        "es" => spanish_to_phonetic(text),
        "en" => english_to_ipa(text),
        _ => String::new(),
    }
}

pub fn hangul_to_romanization(input: &str) -> String {
    const INITIALS: &[&str] = &[
        "g", "kk", "n", "d", "tt", "r", "m", "b", "pp", "s", "ss", "", "j", "jj", "ch", "k", "t", "p", "h",
    ];
    const MEDIALS: &[&str] = &[
        "a", "ae", "ya", "yae", "eo", "e", "yeo", "ye", "o", "wa", "wae", "oe", "yo", "u", "wo", "we", "wi", "yu", "eu", "ui", "i",
    ];
    const FINALS: &[&str] = &[
        "", "k", "k", "ks", "n", "nj", "nh", "t", "l", "lk", "lm", "lb", "ls", "lt", "lp", "lh", "m", "p", "ps", "t", "t", "ng", "t", "t", "k", "t", "p", "t",
    ];

    let mut out = String::with_capacity(input.len() * 2);
    let mut prev_was_hangul = false;

    for ch in input.chars() {
        let code = ch as u32;
        if (0xAC00..=0xD7A3).contains(&code) {
            let idx = code - 0xAC00;
            let ini = (idx / (21 * 28)) as usize;
            let med = ((idx % (21 * 28)) / 28) as usize;
            let fin = (idx % 28) as usize;
            if prev_was_hangul {
                // Keep syllables smoothly readable without excessive hyphens
            }
            out.push_str(INITIALS[ini]);
            out.push_str(MEDIALS[med]);
            out.push_str(FINALS[fin]);
            prev_was_hangul = true;
        } else {
            if prev_was_hangul && ch == ' ' {
                out.push(' ');
            } else {
                out.push(ch);
            }
            prev_was_hangul = false;
        }
    }
    out.trim().to_string()
}

pub fn japanese_kana_to_romaji(input: &str) -> String {
    fn to_hiragana(c: char) -> char {
        let code = c as u32;
        if (0x30A1..=0x30F6).contains(&code) {
            char::from_u32(code - 0x60).unwrap_or(c)
        } else {
            c
        }
    }

    fn digraph_romaji(a: char, b: char) -> Option<&'static str> {
        match (a, b) {
            ('き', 'ゃ') => Some("kya"), ('き', 'ゅ') => Some("kyu"), ('き', 'ょ') => Some("kyo"),
            ('ぎ', 'ゃ') => Some("gya"), ('ぎ', 'ゅ') => Some("gyu"), ('ぎ', 'ょ') => Some("gyo"),
            ('し', 'ゃ') => Some("sha"), ('し', 'ゅ') => Some("shu"), ('し', 'ょ') => Some("sho"),
            ('じ', 'ゃ') => Some("ja"),  ('じ', 'ゅ') => Some("ju"),  ('じ', 'ょ') => Some("jo"),
            ('ち', 'ゃ') => Some("cha"), ('ち', 'ゅ') => Some("chu"), ('ち', 'ょ') => Some("cho"),
            ('に', 'ゃ') => Some("nya"), ('に', 'ゅ') => Some("nyu"), ('に', 'ょ') => Some("nyo"),
            ('ひ', 'ゃ') => Some("hya"), ('ひ', 'ゅ') => Some("hyu"), ('ひ', 'ょ') => Some("hyo"),
            ('び', 'ゃ') => Some("bya"), ('び', 'ゅ') => Some("byu"), ('び', 'ょ') => Some("byo"),
            ('ぴ', 'ゃ') => Some("pya"), ('ぴ', 'ゅ') => Some("pyu"), ('ぴ', 'ょ') => Some("pyo"),
            ('み', 'ゃ') => Some("mya"), ('み', 'ゅ') => Some("myu"), ('み', 'ょ') => Some("myo"),
            ('り', 'ゃ') => Some("rya"), ('り', 'ゅ') => Some("ryu"), ('り', 'ょ') => Some("ryo"),
            ('ふ', 'ぁ') => Some("fa"),  ('ふ', 'ぃ') => Some("fi"),  ('ふ', 'ぇ') => Some("fe"), ('ふ', 'ぉ') => Some("fo"),
            ('て', 'ぃ') => Some("ti"),  ('で', 'ぃ') => Some("di"),
            _ => None,
        }
    }

    fn mono_romaji(a: char) -> Option<&'static str> {
        Some(match a {
            'あ' => "a", 'い' => "i", 'う' => "u", 'え' => "e", 'お' => "o",
            'ぁ' => "a", 'ぃ' => "i", 'ぅ' => "u", 'ぇ' => "e", 'ぉ' => "o",
            'か' => "ka", 'き' => "ki", 'く' => "ku", 'け' => "ke", 'こ' => "ko",
            'が' => "ga", 'ぎ' => "gi", 'ぐ' => "gu", 'げ' => "ge", 'ご' => "go",
            'さ' => "sa", 'し' => "shi", 'す' => "su", 'せ' => "se", 'そ' => "so",
            'ざ' => "za", 'じ' => "ji", 'ず' => "zu", 'ぜ' => "ze", 'ぞ' => "zo",
            'た' => "ta", 'ち' => "chi", 'つ' => "tsu", 'て' => "te", 'と' => "to",
            'だ' => "da", 'ぢ' => "ji", 'づ' => "zu", 'で' => "de", 'ど' => "do",
            'な' => "na", 'に' => "ni", 'ぬ' => "nu", 'ね' => "ne", 'の' => "no",
            'は' => "ha", 'ひ' => "hi", 'ふ' => "fu", 'へ' => "he", 'ほ' => "ho",
            'ば' => "ba", 'び' => "bi", 'ぶ' => "bu", 'べ' => "be", 'ぼ' => "bo",
            'ぱ' => "pa", 'ぴ' => "pi", 'ぷ' => "pu", 'ぺ' => "pe", 'ぽ' => "po",
            'ま' => "ma", 'み' => "mi", 'む' => "mu", 'め' => "me", 'も' => "mo",
            'や' => "ya", 'ゆ' => "yu", 'よ' => "yo",
            'ゃ' => "ya", 'ゅ' => "yu", 'ょ' => "yo",
            'ら' => "ra", 'り' => "ri", 'る' => "ru", 'れ' => "re", 'ろ' => "ro",
            'わ' => "wa", 'を' => "o", 'ん' => "n",
            _ => return None,
        })
    }

    let chars: Vec<char> = input.chars().map(to_hiragana).collect();
    let mut out = String::with_capacity(chars.len() * 2);
    let mut i = 0;
    let mut geminate = false;
    let mut any_kana = false;

    while i < chars.len() {
        let c = chars[i];
        if c == 'っ' {
            geminate = true;
            any_kana = true;
            i += 1;
            continue;
        }
        if c == 'ー' {
            if let Some(last) = out.chars().last() {
                if matches!(last, 'a' | 'i' | 'u' | 'e' | 'o') {
                    out.push(last);
                }
            }
            i += 1;
            continue;
        }
        if i + 1 < chars.len() {
            if let Some(di) = digraph_romaji(c, chars[i + 1]) {
                any_kana = true;
                if geminate {
                    if let Some(first) = di.chars().next() {
                        out.push(first);
                    }
                    geminate = false;
                }
                out.push_str(di);
                i += 2;
                continue;
            }
        }
        if let Some(mo) = mono_romaji(c) {
            any_kana = true;
            if geminate {
                if let Some(first) = mo.chars().next() {
                    if first.is_ascii_alphabetic() {
                        out.push(first);
                    }
                }
                geminate = false;
            }
            out.push_str(mo);
        } else {
            geminate = false;
            out.push(c);
        }
        i += 1;
    }

    if any_kana { out.trim().to_string() } else { String::new() }
}

pub fn cyrillic_to_latin(input: &str) -> String {
    let mut out = String::with_capacity(input.len() * 2);
    let mut prev_space_or_vowel = true;

    for ch in input.chars() {
        let lower = ch.to_lowercase().next().unwrap_or(ch);
        let mapped = match lower {
            'а' => "a", 'б' => "b", 'в' => "v", 'г' => "g", 'д' => "d",
            'е' => if prev_space_or_vowel { "ye" } else { "e" },
            'ё' => "yo", 'ж' => "zh", 'з' => "z", 'и' => "i", 'й' => "y",
            'к' => "k", 'л' => "l", 'м' => "m", 'н' => "n", 'о' => "o",
            'п' => "p", 'р' => "r", 'с' => "s", 'т' => "t", 'у' => "u",
            'ф' => "f", 'х' => "kh", 'ц' => "ts", 'ч' => "ch", 'ш' => "sh",
            'щ' => "shch", 'ъ' => "", 'ы' => "y", 'ь' => "'", 'э' => "e",
            'ю' => "yu", 'я' => "ya",
            _ => {
                out.push(ch);
                prev_space_or_vowel = ch.is_whitespace();
                continue;
            }
        };
        out.push_str(mapped);
        prev_space_or_vowel = matches!(lower, 'а' | 'е' | 'ё' | 'и' | 'о' | 'у' | 'ы' | 'э' | 'ю' | 'я');
    }
    out.trim().to_string()
}

pub fn mandarin_to_pinyin(input: &str) -> String {
    let mut out = String::with_capacity(input.len() * 3);
    let mut prev_was_pinyin = false;
    for ch in input.chars() {
        if let Some(py) = ch.to_pinyin() {
            if prev_was_pinyin {
                out.push(' ');
            }
            out.push_str(py.with_tone());
            prev_was_pinyin = true;
        } else {
            if prev_was_pinyin && !ch.is_whitespace() && !ch.is_ascii_punctuation() {
                out.push(' ');
            }
            out.push(ch);
            prev_was_pinyin = false;
        }
    }
    out.trim().to_string()
}

pub fn cantonese_to_jyutping(input: &str) -> String {
    fn lookup_jyutping(ch: char) -> Option<&'static str> {
        Some(match ch {
            '我' => "ngo5", '你' => "nei5", '佢' => "keoi5", '嘅' => "ge3", '咗' => "zo2",
            '啲' => "di1", '喺' => "hai2", '唔' => "m4", '嚟' => "lai4", '嘢' => "je5",
            '咁' => "gam2", '冇' => "mou5", '係' => "hai6", '邊' => "bin1", '咩' => "me1",
            '呢' => "ne1", '啦' => "laa1", '㗎' => "gaa3", '喎' => "wo3", '嗰' => "go2",
            '諗' => "nam2", '睇' => "tai2", '搵' => "wan2", '仲' => "zung6", '噃' => "bo3",
            '愛' => "oi3", '心' => "sam1", '人' => "jan4", '天' => "tin1", '日' => "jat6",
            '夜' => "je6", '風' => "fung1", '雨' => "jyu5", '夢' => "mung6", '笑' => "siu3",
            '喊' => "haam3", '走' => "zau2", '等' => "dang2", '想' => "soeng2", '知' => "zi1",
            '道' => "dou6", '情' => "cing4", '淚' => "leoi6", '歌' => "go1", '聲' => "sing1",
            '月' => "jyut6", '星' => "sing1", '光' => "gwong1", '影' => "jing2", '路' => "lou6",
            '時' => "si4", '候' => "hau6", '分' => "fan1", '手' => "sau2", '放' => "fong3",
            '開' => "hoi1", '記' => "gei3", '得' => "dak1", '忘' => "mong4", '變' => "bin3",
            '真' => "zan1", '假' => "gaa2", '好' => "hou2", '痛' => "tung3", '苦' => "fu2",
            '甜' => "tim4", '蜜' => "mat6", '家' => "gaa1", '遠' => "jyun5", '近' => "gan6",
            '高' => "gou1", '低' => "dai1", '輕' => "hing1", '重' => "cung5", '白' => "baak6",
            '黑' => "hak1", '紅' => "hung4", '藍' => "laam4", '紫' => "zi2", '金' => "gam1",
            '銀' => "ngan4", '水' => "seoi2", '火' => "fo2", '山' => "saan1", '海' => "hoi2",
            '花' => "faa1", '葉' => "jip6", '飛' => "fei1", '過' => "gwo3", '去' => "heoi3",
            '來' => "loi4", '回' => "wui4", '到' => "dou3", '有' => "jau5", '無' => "mou4",
            '沒' => "mut6", '是' => "si6", '不' => "bat1", '也' => "jaa5", '都' => "dou1",
            '就' => "zau6", '再' => "zoi3", '只' => "zi2", '為' => "wai4", '因' => "jan1",
            '所' => "so2", '以' => "ji5", '但' => "daan6", '如' => "jyu4", '果' => "gwo2",
            '若' => "joek6", '雖' => "seoi1", '然' => "jin4", '和' => "wo4", '與' => "jyu5",
            '同' => "tung4", '在' => "zoi6", '從' => "cung4", '向' => "hoeng3", '給' => "kap1",
            '讓' => "joeng6", '把' => "baa2", '被' => "bei6", '將' => "zoeng1", '曾' => "cang4",
            '經' => "ging1", '已' => "ji5", '正' => "zing3", '會' => "wui5", '能' => "nang4",
            '可' => "ho2", '要' => "jiu3", '該' => "goi1", '願' => "jyun6", '望' => "mong6",
            '希' => "hei1", '怕' => "paa3", '敢' => "gam2", '肯' => "hang2", '說' => "syut3",
            '講' => "gong2", '聽' => "teng1", '看' => "hon3", '見' => "gin3", '問' => "man6",
            '答' => "daap3", '寫' => "se2", '讀' => "duk6", '唱' => "coeng3", '跳' => "tiu3",
            '哭' => "huk1", '睡' => "seoi6", '醒' => "sing2", '生' => "sang1", '死' => "sei2",
            '活' => "wut6", '老' => "lou5", '少' => "siu3", '大' => "daai6", '小' => "siu2",
            '多' => "do1", '長' => "coeng4", '短' => "dyun2", '新' => "san1", '舊' => "gau6",
            '美' => "mei5", '麗' => "lai6", '溫' => "wan1", '暖' => "nyun5", '冷' => "laang5",
            '熱' => "jit6", '春' => "ceon1", '夏' => "haa6", '秋' => "cau1", '冬' => "dung1",
            '一' => "jat1", '二' => "ji6", '三' => "saam1", '四' => "sei3", '五' => "ng5",
            '六' => "luk6", '七' => "cat1", '八' => "baat3", '九' => "gau2", '十' => "sap6",
            '百' => "baak3", '千' => "cin1", '萬' => "maan6", '年' => "nin4", '歲' => "seoi3",
            '秒' => "miu5", '世' => "sai3", '界' => "gaai3", '這' => "ze2", '那' => "naa5",
            '他' => "taa1", '她' => "taa1", '們' => "mun4", '的' => "dik1", '了' => "liu5",
            '著' => "zoek6", '地' => "dei6", '裡' => "leoi5", '中' => "zung1", '上' => "soeng6",
            '下' => "haa6", '前' => "cin4", '後' => "hau6", '左' => "zo2", '右' => "jau6",
            '誰' => "seoi4", '何' => "ho4", '怎' => "zam2", '樣' => "joeng6", '甚' => "sam6",
            '麼' => "mo1", '什' => "sap6", '還' => "waan4", '又' => "jau6", '更' => "gang3",
            '最' => "zeoi3", '太' => "taai3", '很' => "han2", '非' => "fei1", '常' => "soeng4",
            '喜' => "hei2", '歡' => "fun1", '樂' => "lok6", '悲' => "bei1", '傷' => "soeng1",
            '感' => "gam2", '覺' => "gok3", '抱' => "pou5", '吻' => "man5",
            '離' => "lei4", '別' => "bit6", '留' => "lau4", '住' => "zyu6", '陪' => "pui4",
            '伴' => "bun6", '孤' => "gu1", '單' => "daan1", '寂' => "zik6", '寞' => "mok6",
            '空' => "hung1", '虛' => "heoi1", '滿' => "mun5", '全' => "cyun4", '部' => "bou6",
            '半' => "bun3", '點' => "dim2", '滴' => "dik6", '次' => "ci3", '遍' => "pin3",
            '每' => "mui5", '各' => "gok3", '自' => "zi6", '己' => "gei2",
            '話' => "waa6", '語' => "jyu5", '詞' => "ci4", '句' => "geoi3", '字' => "zi6",
            '名' => "meng2", '事' => "si6", '物' => "mat6", '理' => "lei5",
            _ => return None,
        })
    }

    let mut out = String::with_capacity(input.len() * 4);
    let mut prev_was_syllable = false;
    for ch in input.chars() {
        if let Some(jp) = lookup_jyutping(ch) {
            if !jp.is_empty() {
                if prev_was_syllable {
                    out.push(' ');
                }
                out.push_str(jp);
                prev_was_syllable = true;
                continue;
            }
        }
        if let Some(py) = ch.to_pinyin() {
            if prev_was_syllable {
                out.push(' ');
            }
            out.push_str(py.plain());
            prev_was_syllable = true;
        } else {
            out.push(ch);
            prev_was_syllable = false;
        }
    }
    out.trim().to_string()
}

pub fn french_to_phonetic(input: &str) -> String {
    let words: Vec<String> = input
        .split_whitespace()
        .map(|w| {
            let mut s = w.to_lowercase();
            for (pat, rep) in [
                ("eau", "o"), ("aux", "o"), ("au", "o"), ("ou", "u"), ("oi", "wa"),
                ("ai", "ɛ"), ("ei", "ɛ"), ("eu", "ø"), ("œu", "ø"), ("ch", "ʃ"),
                ("gn", "ɲ"), ("qu", "k"), ("ph", "f"), ("ç", "s"), ("é", "e"),
                ("è", "ɛ"), ("ê", "ɛ"), ("à", "a"), ("â", "a"), ("ô", "o"),
                ("û", "y"), ("ù", "y"), ("u", "y"),
            ] {
                s = s.replace(pat, rep);
            }
            s
        })
        .collect();
    let joined = words.join(" ");
    if joined.is_empty() { String::new() } else { format!("/{joined}/") }
}

pub fn spanish_to_phonetic(input: &str) -> String {
    let words: Vec<String> = input
        .split_whitespace()
        .map(|w| {
            let mut s = w.to_lowercase();
            for (pat, rep) in [
                ("ll", "y"), ("ñ", "ny"), ("ch", "tʃ"), ("qu", "k"),
                ("ge", "he"), ("gi", "hi"), ("je", "he"), ("ji", "hi"),
                ("j", "h"), ("ce", "se"), ("ci", "si"), ("z", "s"),
                ("v", "b"), ("á", "a"), ("é", "e"), ("í", "i"), ("ó", "o"), ("ú", "u"),
            ] {
                s = s.replace(pat, rep);
            }
            if s.starts_with('h') && !s.starts_with("he") && !s.starts_with("hi") {
                s = s[1..].to_string();
            }
            s
        })
        .collect();
    let joined = words.join(" ");
    if joined.is_empty() { String::new() } else { format!("/{joined}/") }
}

pub fn english_to_ipa(input: &str) -> String {
    fn dict_ipa(word: &str) -> Option<&'static str> {
        Some(match word {
            "the" => "ðə", "a" => "ə", "an" => "ən", "and" => "ænd", "or" => "ɔː",
            "but" => "bʌt", "in" => "ɪn", "on" => "ɒn", "at" => "æt", "to" => "tuː",
            "for" => "fɔː", "of" => "ɒv", "with" => "wɪð", "from" => "frɒm", "by" => "baɪ",
            "i" => "aɪ", "i'm" => "aɪm", "i'll" => "aɪl", "i've" => "aɪv", "i'd" => "aɪd",
            "you" => "juː", "you're" => "jʊə", "you'll" => "juːl", "your" => "jɔː",
            "we" => "wiː", "we're" => "wɪə", "they" => "ðeɪ", "they're" => "ðeə",
            "he" => "hiː", "she" => "ʃiː", "it" => "ɪt", "it's" => "ɪts",
            "me" => "miː", "my" => "maɪ", "mine" => "maɪn", "our" => "aʊə", "their" => "ðeə",
            "is" => "ɪz", "are" => "ɑː", "was" => "wɒz", "were" => "wɜː", "be" => "biː",
            "been" => "biːn", "have" => "hæv", "has" => "hæz", "had" => "hæd",
            "do" => "duː", "does" => "dʌz", "did" => "dɪd", "don't" => "dəʊnt", "can't" => "kɑːnt",
            "won't" => "wəʊnt", "would" => "wʊd", "could" => "kʊd", "should" => "ʃʊd",
            "just" => "dʒʌst", "now" => "naʊ", "when" => "wen", "where" => "weə", "why" => "waɪ",
            "what" => "wɒt", "who" => "huː", "how" => "haʊ", "that" => "ðæt", "this" => "ðɪs",
            "these" => "ðiːz", "those" => "ðəʊz", "all" => "ɔːl", "one" => "wʌn", "two" => "tuː",
            "love" => "lʌv", "heart" => "hɑːt", "time" => "taɪm", "life" => "laɪf",
            "light" => "laɪt", "lights" => "laɪts", "night" => "naɪt", "day" => "deɪ",
            "eyes" => "aɪz", "home" => "həʊm", "alone" => "əˈləʊn", "stone" => "stəʊn",
            "shine" => "ʃaɪn", "show" => "ʃəʊ", "calling" => "ˈkɔːlɪŋ", "call" => "kɔːl",
            "know" => "nəʊ", "go" => "ɡəʊ", "going" => "ˈɡəʊɪŋ", "gonna" => "ˈɡɒnə", "gotta" => "ˈɡɒtə",
            "come" => "kʌm", "world" => "wɜːld", "through" => "θruː", "thought" => "θɔːt",
            "because" => "bɪˈkɒz", "'cause" => "kəz", "cause" => "kɔːz", "say" => "seɪ",
            "said" => "sed", "see" => "siː", "feel" => "fiːl", "make" => "meɪk", "take" => "teɪk",
            "give" => "ɡɪv", "way" => "weɪ", "away" => "əˈweɪ", "back" => "bæk", "here" => "hɪə",
            "there" => "ðeə", "never" => "ˈnevə", "ever" => "ˈevə", "always" => "ˈɔːlweɪz",
            "only" => "ˈəʊnli", "still" => "stɪl", "more" => "mɔː", "like" => "laɪk",
            "dream" => "driːm", "dreaming" => "ˈdriːmɪŋ", "strong" => "strɒŋ", "myself" => "maɪˈself",
            "someone" => "ˈsʌmwʌn", "baby" => "ˈbeɪbi", "heaven" => "ˈhevən", "broken" => "ˈbrəʊkən",
            _ => return None,
        })
    }

    fn rule_ipa(word: &str) -> String {
        let mut s = word.to_string();
        for (pat, rep) in [
            ("tion", "ʃən"), ("sion", "ʒən"), ("igh", "aɪ"), ("ough", "ɔː"),
            ("ee", "iː"), ("ea", "iː"), ("oo", "uː"), ("ou", "aʊ"), ("ow", "aʊ"),
            ("ai", "eɪ"), ("ay", "eɪ"), ("oa", "əʊ"), ("oi", "ɔɪ"), ("oy", "ɔɪ"),
            ("sh", "ʃ"), ("ch", "tʃ"), ("th", "θ"), ("ng", "ŋ"), ("ph", "f"),
            ("qu", "kw"), ("ck", "k"), ("c", "k"), ("j", "dʒ"), ("y", "j"),
        ] {
            s = s.replace(pat, rep);
        }
        s
    }

    let mut out = Vec::new();
    for raw in input.split_whitespace() {
        let clean = raw.trim_matches(|c: char| !c.is_ascii_alphabetic() && c != '\'').to_lowercase();
        if clean.is_empty() {
            continue;
        }
        if let Some(hit) = dict_ipa(&clean) {
            out.push(hit.to_string());
        } else {
            out.push(rule_ipa(&clean));
        }
    }
    if out.is_empty() {
        String::new()
    } else {
        format!("/{}/", out.join(" "))
    }
}
