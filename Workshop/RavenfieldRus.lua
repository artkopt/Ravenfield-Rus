-- The build tool inserts behaviour(), dictionary and patterns before this source.
local overlayName = "__RavenfieldRusLabel"
local teamNames = { eagle = true, raven = true, spectator = true, ["unknown team"] = true }
local scanInterval = 0.5
local refreshInterval = 0.1
local cache = {}
local cacheCount = 0

local function matchCase(source, entry)
    if source:find("[A-Z]") and not source:find("[a-z]") then
        return entry[2]
    end
    return entry[1]
end

local function direct(source)
    local entry = dictionary[source:lower()]
    return entry and matchCase(source, entry) or nil
end

local function wrapped(source)
    local prefix, rest, suffix = "", source, ""
    while true do
        local tag = rest:match("^(<[^/<>][^<>]*>)")
        if not tag then break end
        prefix = prefix .. tag
        rest = rest:sub(#tag + 1)
    end
    while true do
        local tag = rest:match("(</[^<>]+>)$")
        if not tag then break end
        suffix = tag .. suffix
        rest = rest:sub(1, #rest - #tag)
    end
    if #prefix > 0 and #suffix > 0 and not rest:find("[<>]") then
        return prefix, rest, suffix
    end
    return "", source, ""
end

local function exact(source, teamOnly)
    local leading = source:match("^%s*")
    local trailing = source:match("%s*$")
    if #leading == #source then return source end
    local trimmed = source:sub(#leading + 1, #source - #trailing)
    local prefix, inner, suffix = wrapped(trimmed)
    if teamOnly and not teamNames[inner:lower()] then
        return source
    end
    local translated = direct(inner)
    if translated then
        return leading .. prefix .. translated .. suffix .. trailing
    end
    return source
end

local function translateUncached(source)
    local normalized = source:gsub("\r\n", "\n"):gsub("\r", "\n")
    local result = direct(normalized)
    if result then return result end
    result = exact(normalized, false)
    if result ~= normalized then return result end

    local leading = normalized:match("^%s*")
    local trailing = normalized:match("%s*$")
    local trimmed = normalized:sub(#leading + 1, #normalized - #trailing)
    local patternInput = trimmed:gsub("\\n", "\n")
    result = direct(patternInput)
    if result then return leading .. result .. trailing end

    for _, rule in ipairs(patterns) do
        local captures = { patternInput:match(rule[1]) }
        if #captures > 0 then
            local replacement = rule[2]:gsub("%$(%d+)", function(token)
                local index = tonumber(token)
                local captured = captures[index] or ""
                local policy = rule[3][index]
                if policy then
                    return exact(captured, policy == "team")
                end
                return captured
            end)
            return leading .. replacement .. trailing
        end
    end
    return source
end

function RavenfieldRus:TranslateText(source)
    if type(source) ~= "string" or #source > 16000 or not source:find("[A-Za-z]") then
        return source
    end
    local translated = cache[source]
    if translated ~= nil then return translated end
    translated = translateUncached(source)
    if cacheCount < 8192 and #source <= 1000 then
        cache[source] = translated
        cacheCount = cacheCount + 1
    end
    return translated
end

local function unsuitableMarkup(source)
    local lower = source:lower()
    return lower:find("<sprite", 1, true) or lower:find("<font", 1, true)
        or lower:find("<material", 1, true) or lower:find("<link", 1, true)
        or lower:find("<voffset", 1, true) or lower:find("<space", 1, true)
        or lower:find("<alpha", 1, true) or lower:find("<style", 1, true)
        or lower:find("<noparse", 1, true) or lower:find("<mark", 1, true)
end

local function contextFor(label)
    local object = label.gameObject
    if not object or object.name == overlayName then return nil end
    if not object.activeInHierarchy then return nil end
    if object.GetComponentInParent(InputField) ~= nil then return nil end

    local transform = object.transform
    local parts = {}
    local alignment = "center"
    for _ = 1, 16 do
        if not transform then break end
        local name = (transform.gameObject.name or ""):lower()
        if name == overlayName:lower() then return nil end
        if name:find("inputfield", 1, true) or name:find("input field", 1, true)
            or name == "text area" or name == "textarea" then
            return nil
        end
        if name:find("left", 1, true) or name:find("description", 1, true)
            or name:find("tooltip", 1, true) or name:find("hint", 1, true) then
            alignment = "left"
        elseif name:find("right", 1, true) then
            alignment = "right"
        end
        parts[#parts + 1] = name
        transform = transform.parent
    end

    local path = table.concat(parts, "/")
    -- Player and save names must remain exactly as created by the player.
    if path:find("player name", 1, true) or path:find("playername", 1, true)
        or path:find("bot name", 1, true) or path:find("botname", 1, true)
        or path:find("actor name", 1, true) or path:find("actorname", 1, true)
        or path:find("save name", 1, true) or path:find("savename", 1, true)
        or path:find("config name", 1, true) or path:find("username", 1, true)
        or path:find("mod title", 1, true) or path:find("mod name", 1, true) then
        return nil
    end
    return alignment
end

local function setVisibleColor(label, color)
    label.color = Color(color.r, color.g, color.b, color.a)
end

local function conceal(label, color)
    label.color = Color(color.r, color.g, color.b, 0)
end

function RavenfieldRus:ReportFailure(message)
    if self.errorCount >= 5 then return end
    self.errorCount = self.errorCount + 1
    print("[Ravenfield-Rus] UI translation: " .. tostring(message))
end

function RavenfieldRus:CreateOverlay(label, alignment, legacy)
    local target = alignment == "left" and self.targets.labelLeft
        or alignment == "right" and self.targets.labelRight
        or self.targets.labelCenter
    local root = GameObject.Instantiate(target, label.transform)
    root.name = overlayName
    local display = root.GetComponent(Text)
    if not display then
        GameObject.Destroy(root)
        error("Missing Text component on translation prefab")
    end

    local originalRect = label.transform.asRectTransform
    local height = originalRect and originalRect.rect.height or 30
    local size = legacy and label.fontSize or math.min(48, math.floor(height * 0.68))
    if not legacy and #label.text > 80 then
        size = math.min(size, 24)
    end
    size = math.max(8, size)
    display.fontSize = size
    display.resizeTextMaxSize = size
    display.resizeTextMinSize = math.max(7, math.floor(size * 0.5))
    display.resizeTextForBestFit = true
    display.raycastTarget = false
    return { label = label, root = root, display = display, originalColor = label.color,
        legacy = legacy, lastSource = nil, translated = nil }
end

function RavenfieldRus:Restore(record)
    pcall(function()
        if record.label and record.label.gameObject and record.label.color.a == 0 then
            setVisibleColor(record.label, record.originalColor)
        end
    end)
    if record.root then GameObject.Destroy(record.root) end
end

function RavenfieldRus:RefreshRecord(record)
    local label = record.label
    if not label or not label.gameObject then return false end
    if not label.gameObject.activeInHierarchy then return true end
    if record.legacy and not label.IsActive() then
        return false
    end

    local source = label.text
    if source ~= record.lastSource then
        local translated = self:TranslateText(source)
        if translated == source or unsuitableMarkup(translated) then
            return false
        end
        record.lastSource = source
        record.translated = translated
        record.display.text = translated
    end

    local color = label.color
    if color.a > 0 then
        record.originalColor = color
        conceal(label, color)
    end
    setVisibleColor(record.display, record.originalColor)
    return true
end

function RavenfieldRus:DiscoverLabel(label, legacy)
    if self.records[label] then return end
    local source = label.text
    if type(source) ~= "string" or source == "" then return end
    local translated = self:TranslateText(source)
    if translated == source or unsuitableMarkup(translated) or label.color.a <= 0 then return end
    if legacy and not label.IsActive() then return end
    local alignment = contextFor(label)
    if not alignment then return end

    local record = self:CreateOverlay(label, alignment, legacy)
    self.records[label] = record
    local success, keep = pcall(self.RefreshRecord, self, record)
    if not success or not keep then
        pcall(self.Restore, self, record)
        self.records[label] = nil
        if not success then self:ReportFailure(keep) end
    end
end

function RavenfieldRus:Scan()
    for _, label in ipairs(GameObject.FindObjectsOfType(Text)) do
        local success, message = pcall(self.DiscoverLabel, self, label, true)
        if not success then self:ReportFailure(message) end
    end
    for _, label in ipairs(GameObject.FindObjectsOfType(TextMeshProUGUI)) do
        local success, message = pcall(self.DiscoverLabel, self, label, false)
        if not success then self:ReportFailure(message) end
    end
end

function RavenfieldRus:Start()
    self.records = {}
    self.errorCount = 0
    self.nextScan = 0
    self.nextRefresh = 0
    print("[Ravenfield-Rus] RavenScript localization started")
end

function RavenfieldRus:Update()
    local now = Time.unscaledTime
    if now >= self.nextRefresh then
        self.nextRefresh = now + refreshInterval
        for label, record in pairs(self.records) do
            local success, keep = pcall(self.RefreshRecord, self, record)
            if not success or not keep then
                pcall(self.Restore, self, record)
                self.records[label] = nil
                if not success then self:ReportFailure(keep) end
            end
        end
    end
    if now >= self.nextScan then
        self.nextScan = now + scanInterval
        local success, message = pcall(self.Scan, self)
        if not success then self:ReportFailure(message) end
    end
end

function RavenfieldRus:OnDisable()
    if not self.records then return end
    for _, record in pairs(self.records) do
        pcall(self.Restore, self, record)
    end
    self.records = {}
end

function RavenfieldRus:OnEnable()
    self.nextScan = 0
    self.nextRefresh = 0
end

function RavenfieldRus:OnDestroy()
    self:OnDisable()
end
