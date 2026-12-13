-- Optional UE4SS observer. No action when launched outside Pukey Modloader.
local dir = os.getenv("PUKEY_HOOKS")
if not dir or dir == "" then return end
local requests = dir .. "/hooks.txt"
local events = dir .. "/events.tsv"
local active, queue, wanted = {}, {"status\tbridge\tready"}, {}
local pending = false
local counter = 0

local function push(phase, path, name)
    if #queue >= 128 then return end
    local value = tostring(name):gsub("[\t\r\n]", " "):sub(1, 512)
    queue[#queue+1] = phase .. "\t" .. path .. "\t" .. value
end

local function observe(path, phase)
    return function(self)
        if #queue >= 128 or not wanted[path] then return end
        local ok, name = pcall(function() return self:get():GetFullName() end)
        push(phase, path, ok and name or "")
    end
end

local function bind(path)
    if path:sub(1,8) == "/Script/" then
        return RegisterHook(path, observe(path,"Before"), observe(path,"After"))
    end
    return RegisterHook(path, observe(path,"After"))
end

local function update()
    local f = io.open(requests, "r")
    if not f then return end
    wanted = {}
    for path in f:lines() do
        if path:match("^/[%w_./]+:[%w_]+$") then wanted[path] = true end
    end
    f:close()
    for path, pair in pairs(active) do
        if not wanted[path] and pcall(UnregisterHook, path, pair[1], pair[2]) then
            active[path] = nil
        end
    end
    for path in pairs(wanted) do
        if not active[path] then
            local ok, pre, post = pcall(bind, path)
            if ok and pre and post then
                active[path] = {pre,post}
                push("status",path,"registered")
            elseif counter == 0 then
                push("status",path,"waiting for UFunction")
            end
        end
    end
end

local function pulse()
    if counter % 10 == 0 then update() end
    counter = (counter+1) % 100
    if #queue == 0 then return end
    local f = io.open(events .. ".tmp", "wb")
    if not f then return end
    f:write(table.concat(queue,"\n"),"\n")
    f:close()
    if os.rename(events .. ".tmp", events) then queue = {} end
end

local menu = dofile(dir .. "/../../adapters/UE4SS/PukeyBridge/Scripts/menu.lua")
local ui = dofile(dir .. "/../../adapters/UE4SS/PukeyBridge/Scripts/ui.lua")
local state = {}
local data = dofile(dir .. "/../../adapters/UE4SS/PukeyBridge/Scripts/data.lua")
local toggle, failure, frame = false, nil, 0
RegisterKeyBind(Key.F10, function() toggle = true end)
local function tick()
    local ok, err = pcall(menu, false, toggle, state)
    toggle = false
    if not ok and err ~= failure then print("[Pukey] UI: "..tostring(err).."\n"); failure = err end
    frame = (frame + 1) % 4
    local drawn,problem=pcall(ui,state,frame==0)
    if not drawn and problem~=failure then print("[Pukey] UI API: "..tostring(problem).."\n");failure=problem end
    if frame == 0 then
        pulse()
        local success, problem = pcall(data)
        if not success and problem ~= failure then
            print("[Pukey] Data: "..tostring(problem).."\n")
            failure=problem
        end
    end
end
print("[Pukey] Bridge online\n")
LoopAsync(25, function()
    if not pending then
        pending = true
        ExecuteInGameThread(function()
            local ok,err=pcall(tick)
            pending=false
            if not ok and err~=failure then print("[Pukey] "..tostring(err).."\n");failure=err end
        end)
    end
    return false
end)
