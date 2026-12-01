"""A BlueZ the tests can command, on a private bus. Written apart from the app so they do not share mistakes."""

import os

import dbus
import dbus.mainloop.glib
import dbus.service
from gi.repository import GLib

dbus.mainloop.glib.DBusGMainLoop(set_as_default=True)

BLUEZ = "org.bluez"
DEVICE = "org.bluez.Device1"
ADAPTER = "org.bluez.Adapter1"
BATTERY = "org.bluez.Battery1"
MANAGER = "org.freedesktop.DBus.ObjectManager"
PROPERTIES = "org.freedesktop.DBus.Properties"
FAKE = "org.bluebetter.Fake"
ADAPTER_PATH = "/org/bluez/hci0"
SECOND_ADAPTER = "/org/bluez/hci1"


class BluezError(dbus.DBusException):
    def __init__(self, name):
        super().__init__("fake", name="org.bluez.Error." + name)


class Node(dbus.service.Object):
    def __init__(self, bus, path, interfaces):
        super().__init__(bus, path)
        self.path = path
        self.interfaces = interfaces

    def put(self, interface, **values):
        self.interfaces.setdefault(interface, {}).update(values)
        self.PropertiesChanged(interface, values, [])

    @dbus.service.signal(PROPERTIES, signature="sa{sv}as")
    def PropertiesChanged(self, interface, changed, invalidated):
        pass

    @dbus.service.method(PROPERTIES, in_signature="ssv")
    def Set(self, interface, name, value):
        self.put(interface, **{str(name): value})

    @dbus.service.method(PROPERTIES, in_signature="ss", out_signature="v")
    def Get(self, interface, name):
        return self.interfaces[interface][name]


class Device(Node):
    mode = "normal"

    @property
    def state(self):
        return self.interfaces[DEVICE]

    @dbus.service.method(DEVICE)
    def Connect(self):
        if self.mode == "ignores":
            return
        if self.mode == "unreachable":
            raise BluezError("Failed")
        self.put(DEVICE, Connected=dbus.Boolean(True))
        if self.mode == "late error":
            raise BluezError("InProgress")

    @dbus.service.method(DEVICE)
    def Disconnect(self):
        if self.mode != "ignores":
            self.put(DEVICE, Connected=dbus.Boolean(False))

    @dbus.service.method(DEVICE, async_callbacks=("done", "fail"))
    def Pair(self, done, fail):
        def succeed(*_):
            self.put(DEVICE, Paired=dbus.Boolean(True))
            done()

        def refuse(error):
            root.log.append("agent: " + error.get_dbus_name())
            fail(BluezError("AuthenticationRejected"))

        if self.mode == "unreachable":
            return fail(BluezError("ConnectionAttemptFailed"))
        if self.mode == "already paired":
            return fail(BluezError("AlreadyExists"))
        if root.agent is None:
            return fail(BluezError("AuthenticationFailed"))

        agent = dbus.Interface(bus.get_object(*root.agent, introspect=False), "org.bluez.Agent1")
        path = dbus.ObjectPath(self.path)
        answers = {"reply_handler": succeed, "error_handler": refuse, "timeout": 20}
        if self.mode == "confirm":
            agent.RequestConfirmation(path, dbus.UInt32(1234), signature="ou", **answers)
        elif self.mode == "show passkey":
            agent.DisplayPasskey(path, dbus.UInt32(42), dbus.UInt16(0), signature="ouq", **answers)
        elif self.mode == "show pin":
            agent.DisplayPinCode(path, "0007", signature="os", **answers)
        elif self.mode == "ask pin":
            agent.RequestPinCode(path, signature="o", **answers)
        elif self.mode == "another device":
            agent.RequestConfirmation(dbus.ObjectPath(ADAPTER_PATH + "/dev_stranger"), dbus.UInt32(1), signature="ou", **answers)
        else:
            agent.RequestAuthorization(path, signature="o", **answers)


class Adapter(Node):
    @dbus.service.method(ADAPTER)
    def StartDiscovery(self):
        self.put(ADAPTER, Discovering=dbus.Boolean(True))

    @dbus.service.method(ADAPTER)
    def StopDiscovery(self):
        if not self.interfaces[ADAPTER]["Discovering"]:
            raise BluezError("Failed")
        self.put(ADAPTER, Discovering=dbus.Boolean(False))

    @dbus.service.method(ADAPTER, in_signature="o")
    def RemoveDevice(self, path):
        root.log.append(("remove " if self.path == ADAPTER_PATH else "second remove ") + path)
        if nodes[path].mode != "ignores":
            nodes[path].remove_from_connection()
            del nodes[path]
            manager.InterfacesRemoved(path, [DEVICE])


class Root(dbus.service.Object):
    agent = None
    capability = ""
    log = []

    @dbus.service.method("org.bluez.AgentManager1", in_signature="os", sender_keyword="sender")
    def RegisterAgent(self, path, capability, sender=None):
        self.agent = (sender, path)
        self.capability = capability

    @dbus.service.method("org.bluez.AgentManager1", in_signature="o")
    def UnregisterAgent(self, path):
        self.agent = None

    @dbus.service.method(FAKE, in_signature="sssbbb")
    def Add(self, address, name, icon, paired, connected, nearby):
        path = ADAPTER_PATH + "/dev_" + address.replace(":", "_")
        state = {"Address": address, "Alias": name or address, "Icon": icon, "Adapter": dbus.ObjectPath(ADAPTER_PATH),
                 "Paired": paired, "Connected": connected, "Trusted": dbus.Boolean(False)}
        if name:
            state["Name"] = name
        if nearby:
            state["RSSI"] = dbus.Int16(-50)
        nodes[path] = Device(bus, path, {DEVICE: state})
        manager.InterfacesAdded(path, nodes[path].interfaces)

    @dbus.service.method(FAKE)
    def AddAdapter(self):
        nodes[SECOND_ADAPTER] = Adapter(bus, SECOND_ADAPTER, {ADAPTER: {"Powered": dbus.Boolean(True), "Discovering": dbus.Boolean(False)}})
        path = SECOND_ADAPTER + "/dev_AA_BB_CC_00_00_04"
        nodes[path] = Device(bus, path, {DEVICE: {"Address": "AA:BB:CC:00:00:04", "Alias": "Second", "Paired": dbus.Boolean(True), "Connected": dbus.Boolean(False)}})

    @dbus.service.method(FAKE, in_signature="ss")
    def Mode(self, address, mode):
        nodes[ADAPTER_PATH + "/dev_" + address.replace(":", "_")].mode = mode

    @dbus.service.method(FAKE, in_signature="sy")
    def Battery(self, address, percent):
        nodes[ADAPTER_PATH + "/dev_" + address.replace(":", "_")].put(BATTERY, Percentage=dbus.Byte(percent))

    @dbus.service.method(FAKE, in_signature="b")
    def Power(self, on):
        nodes[ADAPTER_PATH].put(ADAPTER, Powered=on)
        if not on:
            nodes[ADAPTER_PATH].put(ADAPTER, Discovering=dbus.Boolean(False))
            for node in nodes.values():
                if isinstance(node, Device):
                    node.put(DEVICE, Connected=dbus.Boolean(False))

    @dbus.service.method(FAKE, out_signature="as")
    def Log(self):
        return dbus.Array(self.log, signature="s")

    @dbus.service.method(FAKE, in_signature="ss", out_signature="s")
    def State(self, path, name):
        interface = ADAPTER if path in (ADAPTER_PATH, SECOND_ADAPTER) else DEVICE
        return str(nodes[path].interfaces[interface].get(name, ""))

    @dbus.service.method(FAKE, out_signature="b")
    def HasAgent(self):
        return self.agent is not None


class Manager(dbus.service.Object):
    @dbus.service.method(MANAGER, out_signature="a{oa{sa{sv}}}")
    def GetManagedObjects(self):
        if any(getattr(n, "mode", "") == "die when read" for n in nodes.values()):
            os._exit(1)
        return dbus.Dictionary({p: n.interfaces for p, n in nodes.items()}, signature="oa{sa{sv}}")

    @dbus.service.signal(MANAGER, signature="oa{sa{sv}}")
    def InterfacesAdded(self, path, interfaces):
        pass

    @dbus.service.signal(MANAGER, signature="oas")
    def InterfacesRemoved(self, path, interfaces):
        pass


bus = dbus.SystemBus()
nodes = {}
manager = Manager(bus, "/")
root = Root(bus, "/org/bluez")
nodes[ADAPTER_PATH] = Adapter(bus, ADAPTER_PATH, {ADAPTER: {"Address": "00:00:00:00:00:01", "Powered": dbus.Boolean(True), "Discovering": dbus.Boolean(False)}})
name = dbus.service.BusName(BLUEZ, bus)
print("ready", flush=True)
GLib.MainLoop().run()
