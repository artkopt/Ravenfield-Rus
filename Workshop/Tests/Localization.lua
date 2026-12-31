local checks = 0
local function check(actual, expected, description)
    assert(actual == expected, description .. ": expected " .. tostring(expected) .. ", got " .. tostring(actual))
    checks = checks + 1
end

check(RavenfieldRus:TranslateText("PLAY"), "ИГРАТЬ", "uppercase")
check(RavenfieldRus:TranslateText("Options"), "Настройки", "normal case")
check(RavenfieldRus:TranslateText("  LANDING  "), "  МЕСТО ВЫСАДКИ  ", "whitespace")
check(RavenfieldRus:TranslateText("SPAWNING AT Farm IN 5"), "ТОЧКА: Ферма — ВОЗРОЖДЕНИЕ ЧЕРЕЗ 5", "dynamic map")
check(RavenfieldRus:TranslateText("BOT AMOUNT: Custom Team"), "ЧИСЛО БОТОВ: Custom Team", "custom team preserved")
check(RavenfieldRus:TranslateText("KILLED PlayerName"), "УБИТ: PlayerName", "actor name preserved")
check(RavenfieldRus:TranslateText("<b><color=#0065FF>Eagle</color></b>"), "<b><color=#0065FF>Орёл</color></b>", "nested rich text")
check(RavenfieldRus:TranslateText("Destroy Ammo Crates 1/2"), "Уничтожить ящики с боеприпасами 1/2", "priority dynamic match")
check(RavenfieldRus:TranslateText("100 m"), "100 м", "units")
check(RavenfieldRus:TranslateText("Unknown custom text"), "Unknown custom text", "unknown preserved")

Text, TextMeshProUGUI, InputField = {}, {}, {}
Time = {unscaledTime = 0}
function Color(r,g,b,a) return {r=r,g=g,b=b,a=a} end

local objects = {}
local instantiated = 0
local destroyed = 0

local function createLabel(text, name, legacy, input)
    local object = {name=name, activeInHierarchy=true}
    local transform = {gameObject=object, asRectTransform={rect={height=36}}}
    object.transform = transform
    object.GetComponentInParent = function(t) if t==InputField and input then return {} end end
    local label = {text=text,color=Color(1,1,1,1),gameObject=object,transform=transform,fontSize=20}
    label.IsActive = function() return true end
    objects[#objects+1] = {label=label,legacy=legacy}
    return label
end
GameObject = {}
function GameObject.FindObjectsOfType(kind)
    local result = {}
    for _, item in ipairs(objects) do
        if (kind==Text and item.legacy) or (kind==TextMeshProUGUI and not item.legacy) then
            result[#result+1]=item.label
        end
    end
    return result
end
function GameObject.Instantiate(prefab,parent)
    instantiated = instantiated+1
    local display = {text="",color=Color(1,1,1,1)}
    local object = {GetComponent=function(t) return display end}
    return object
end
function GameObject.Destroy(o) destroyed=destroyed+1 end

local legacy = createLabel("OPTIONS", "SettingsLabel", true, false)
local tmp = createLabel("DEPLOY", "DeployLabel", false, false)
local input = createLabel("DEFAULT", "InputField", true, true)
local unknown = createLabel("My own label", "Name", true, false)
local instance = {targets={labelCenter={},labelLeft={},labelRight={}}}
setmetatable(instance,{__index=RavenfieldRus})
instance:Start()
instance:Update()
check(instantiated,2,"only known eligible UI labels receive overlays")
check(legacy.text,"OPTIONS","original legacy value remains intact")
check(tmp.text,"DEPLOY","original TMP value remains intact")
check(legacy.color.a,0,"original hidden")
check(instance.records[legacy].display.text,"НАСТРОЙКИ","legacy display")
check(instance.records[tmp].display.text,"В БОЙ","TMP display")
check(input.color.a,1,"user input remains visible")

legacy.text="PLAY"
Time.unscaledTime=0.2
instance:Update()
check(instance.records[legacy].display.text,"ИГРАТЬ","dynamic label updated")
check(instantiated,2,"overlay reused")
legacy.text="My unique text"
Time.unscaledTime=0.4
instance:Update()
check(legacy.color.a,1,"unknown value restored")
check(instance.records[legacy],nil,"record removed")
instance:OnDisable()
check(tmp.color.a,1,"remaining overlay restored when disabled")
check(destroyed,2,"all overlays destroyed")
return checks
