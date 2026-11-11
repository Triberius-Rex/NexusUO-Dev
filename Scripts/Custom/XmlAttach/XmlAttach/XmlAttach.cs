#define ServUO
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net.Mail;
using System.Reflection;

using Server.Commands;
using Server.Commands.Generic;
using Server.Gumps;
using Server.Items;
using Server.Misc;
using Server.Mobiles;
using Server.Network;
using Server.Targeting;

namespace Server.Engines.XmlSpawner2
{
    [AttributeUsage(AttributeTargets.Constructor)]
    public class Attachable : Attribute
    {
        public Attachable()
        {
        }
    }

    public class ASerial
    {
        private readonly int m_SerialValue;

        public int Value => m_SerialValue;

        public ASerial(int serial)
        {
            m_SerialValue = serial;
        }

        private static int m_GlobalSerialValue;

        public static bool serialInitialized = false;

        public static ASerial NewSerial()
        {
            if (!serialInitialized) return new ASerial(0);

            if (m_GlobalSerialValue == int.MaxValue || m_GlobalSerialValue < 0) m_GlobalSerialValue = 0;

            int newserialno = m_GlobalSerialValue + 1;

            while (XmlAttach.AllAttachments.ContainsKey(newserialno))
            {
                newserialno++;
                if (newserialno == int.MaxValue || newserialno < 0) newserialno = 1;
            }

            m_GlobalSerialValue = newserialno;

            return new ASerial(m_GlobalSerialValue);
        }

        internal static void GlobalSerialize(GenericWriter writer)
        {
            writer.Write(m_GlobalSerialValue);
        }

        internal static void GlobalDeserialize(GenericReader reader)
        {
            m_GlobalSerialValue = reader.ReadInt();
        }
    }
}
namespace Server.Engines.XmlSpawner2
{
    public class XmlAttach
    {
        private static readonly Type m_AttachableType = typeof(Attachable);

        public static bool IsAttachable(ConstructorInfo ctor)
        {
            return ctor.IsDefined(m_AttachableType, false);
        }

        public static void HashSerial(ASerial key, XmlAttachment o)
        {
            if (key.Value != 0)
            {
                AllAttachments[key.Value] = o;
            }
            else
            {
                UnassignedAttachments.Add(o);
            }
        }

        public static Dictionary<Item, List<XmlAttachment>> ItemAttachments = new Dictionary<Item, List<XmlAttachment>>();
        public static Dictionary<Mobile, List<XmlAttachment>> MobileAttachments = new Dictionary<Mobile, List<XmlAttachment>>();
        public static Dictionary<int, XmlAttachment> AllAttachments = new Dictionary<int, XmlAttachment>();
        private static readonly List<XmlAttachment> UnassignedAttachments = new List<XmlAttachment>();

        public static bool HasAttachments(object o)
        {
            if (o == null) return false;

            if (o is Item && ItemAttachments.TryGetValue((Item)o, out List<XmlAttachment> alist))
            {
                if (alist == null || alist.Count == 0) return false;

                foreach (XmlAttachment a in alist)
                {
                    if (!a.Deleted) return true;
                }
                return false;
            }

            if (o is Mobile && MobileAttachments.TryGetValue((Mobile)o, out alist))
            {
                if (alist == null || alist.Count == 0) return false;

                foreach (XmlAttachment a in alist)
                {
                    if (!a.Deleted) return true;
                }
                return false;
            }

            return false;
        }

        public static XmlAttachment[] Values
        {
            get
            {
                XmlAttachment[] valuearray = new XmlAttachment[XmlAttach.AllAttachments.Count];
                XmlAttach.AllAttachments.Values.CopyTo(valuearray, 0);
                return valuearray;
            }
        }

        public static void Configure()
        {
            EventSink.WorldLoad += new WorldLoadEventHandler(Load);
            EventSink.WorldSave += new WorldSaveEventHandler(Save);
        }

        public static void Initialize()
        {
            ASerial.serialInitialized = true;

            foreach (XmlAttachment a in UnassignedAttachments)
            {
                ASerial serial = ASerial.NewSerial();
                a.Serial = serial;
                XmlAttach.HashSerial(serial, a);
            }

            EventSink.Speech += new SpeechEventHandler(EventSink_Speech);
            EventSink.Movement += new MovementEventHandler(EventSink_Movement);

            CommandSystem.Register("GetAtt", AccessLevel.GameMaster, new CommandEventHandler(GetAttachments_OnCommand));
            CommandSystem.Register("AddAtt", AccessLevel.GameMaster, new CommandEventHandler(AddAttachment_OnCommand));
            
            TargetCommands.Register(new AddAttCommand());
            TargetCommands.Register(new DelAttCommand());
            CommandSystem.Register("AvailAtt", AccessLevel.GameMaster, new CommandEventHandler(ListAvailableAttachments_OnCommand));
        }
        // =========================================================================
        // MODERN TRUEUO COMPATIBLE ADDATT COMMAND INFRASTRUCTURE
        // Cleaned up to match modern .NET 10 single-argument ValidateArgs overloads
        // =========================================================================
        public class AddAttCommand : BaseCommand
        {
            public AddAttCommand()
            {
                AccessLevel = AccessLevel.GameMaster;
                Supports = CommandSupport.All;
                Commands = new string[] { "AddAtt" };
                ObjectTypes = ObjectTypes.Both;
                Usage = "AddAtt type [args]";
                Description = "Adds an attachment to the targeted object.";
                ListOptimized = true;
            }

            public override bool ValidateArgs(CommandEventArgs e)
            {
                if (e.Arguments.Length >= 1)
                    return true;

                e.Mobile.SendMessage("Usage: " + Usage);
                return false;
            }

            public override void ExecuteList(CommandEventArgs e, ArrayList list)
            {
                if (e != null && list != null && e.Length >= 1)
                {
                    int nargs = e.Arguments.Length - 1;
                    string[] args = new string[nargs];

                    for (int j = 0; j < nargs; j++)
                    {
                        args[j] = e.Arguments[j + 1];
                    }

                    Type attachtype = SpawnerType.GetType(e.Arguments[0]);

                    if (attachtype != null && attachtype.IsSubclassOf(typeof(XmlAttachment)))
                    {
                        int count = 0;

                        for (int i = 0; i < list.Count; ++i)
                        {
                            XmlAttachment o = (XmlAttachment)XmlSpawner.CreateObject(attachtype, args, false);

                            if (o == null)
                            {
                                AddResponse(string.Format("Unable to construct {0} with specified args", attachtype.Name));
                                break;
                            }

                            if (XmlAttach.AttachTo(null, list[i], o, true))
                            {
                                if (list.Count < 10)
                                {
                                    AddResponse(string.Format("Added {0} to {1}", attachtype.Name, list[i]));
                                }
                                count++;
                            }
                            else
                            {
                                LogFailure(string.Format("Attachment {0} not added to {1}", attachtype.Name, list[i]));
                            }
                        }
                        if (count > 0)
                        {
                            AddResponse(string.Format("Attachment {0} has been added [{1}]", attachtype.Name, count));
                        }
                        else
                        {
                            AddResponse(string.Format("Attachment {0} not added", attachtype.Name));
                        }
                    }
                    else
                    {
                        AddResponse(string.Format("Invalid attachment type {0}", e.Arguments[0]));
                    }
                }
            }
        }

        // =========================================================================
        // MODERN TRUEUO COMPATIBLE DELATT COMMAND INFRASTRUCTURE
        // Cleaned up to match modern .NET 10 single-argument ValidateArgs overloads
        // =========================================================================
        public class DelAttCommand : BaseCommand
        {
            public DelAttCommand()
            {
                AccessLevel = AccessLevel.GameMaster;
                Supports = CommandSupport.All;
                Commands = new string[] { "DelAtt" };
                ObjectTypes = ObjectTypes.Both;
                Usage = "DelAtt type";
                Description = "Deletes an attachment on the targeted object.";
                ListOptimized = true;
            }

            public override bool ValidateArgs(CommandEventArgs e)
            {
                if (e.Arguments.Length >= 1)
                    return true;

                e.Mobile.SendMessage("Usage: " + Usage);
                return false;
            }

            public override void ExecuteList(CommandEventArgs e, ArrayList list)
            {
                if (e != null && list != null && e.Length >= 1)
                {
                    Type attachtype = SpawnerType.GetType(e.Arguments[0]);

                    if (attachtype != null && attachtype.IsSubclassOf(typeof(XmlAttachment)))
                    {
                        int count = 0;

                        for (int i = 0; i < list.Count; ++i)
                        {
                            List<XmlAttachment> alist = XmlAttach.FindAttachments(list[i], attachtype);

                            if (alist != null)
                            {
                                foreach (XmlAttachment a in alist)
                                {
                                    a.Delete();
                                    if (list.Count < 10)
                                    {
                                        AddResponse(string.Format("Deleted {0} from {1}", attachtype.Name, list[i]));
                                    }
                                    count++;
                                }
                            }
                        }

                        if (count > 0)
                        {
                            AddResponse(string.Format("Attachment {0} has been deleted [{1}]", attachtype.Name, count));
                        }
                        else
                        {
                            AddResponse(string.Format("Attachment {0} not deleted", attachtype.Name));
                        }
                    }
                    else
                    {
                        AddResponse(string.Format("Invalid attachment type {0}", e.Arguments[0]));
                    }
                }
            }
        }
        public static void CleanUp()
        {
            foreach (XmlAttachment a in XmlAttach.Values)
            {
                if (a.OwnedBy == null || (a.OwnedBy is Mobile && ((Mobile)a.OwnedBy).Deleted) || (a.OwnedBy is Item && ((Item)a.OwnedBy).Deleted))
                {
                    a.Delete();
                }
            }
        }

        public static void Save(WorldSaveEventArgs e)
        {
            if (XmlAttach.MobileAttachments == null && XmlAttach.ItemAttachments == null) return;

            CleanUp();

            if (!Directory.Exists("Saves/Attachments"))
                Directory.CreateDirectory("Saves/Attachments");

            string filePath = Path.Combine("Saves/Attachments", "Attachments.bin");        
            string imaPath = Path.Combine("Saves/Attachments", "Attachments.ima");         
            string fpiPath = Path.Combine("Saves/Attachments", "Attachments.fpi");        

            BinaryFileWriter writer = null;
            BinaryFileWriter imawriter = null;
            BinaryFileWriter fpiwriter = null;

            try
            {
                writer = new BinaryFileWriter(filePath, true);
                imawriter = new BinaryFileWriter(imaPath, true);
                fpiwriter = new BinaryFileWriter(fpiPath, true);
            }
            catch (Exception err)
            {
                ErrorReporter.GenerateErrorReport(err.ToString());
                return;
            }

            if (writer != null && imawriter != null && fpiwriter != null)
            {
                ASerial.GlobalSerialize(writer);
                XmlAttach.FullDefrag();

                if (XmlAttach.AllAttachments != null)
                {
                    writer.Write(XmlAttach.AllAttachments.Count);

                    XmlAttachment[] valuearray = new XmlAttachment[XmlAttach.AllAttachments.Count];
                    XmlAttach.AllAttachments.Values.CopyTo(valuearray, 0);

                    int[] keyarray = new int[XmlAttach.AllAttachments.Count];
                    XmlAttach.AllAttachments.Keys.CopyTo(keyarray, 0);

                    for (int i = 0; i < keyarray.Length; i++)
                    {
                        writer.Write(keyarray[i]);
                        writer.Write(valuearray[i].GetType().ToString());
                        valuearray[i].Serialize(writer);
                        fpiwriter.Write(writer.Position);
                    }
                }
                else
                {
                    writer.Write(0);
                }

                writer.Close();

                if (XmlAttach.MobileAttachments != null)
                {
                    imawriter.Write(XmlAttach.MobileAttachments.Count);

                    List<XmlAttachment>[] valuearray = new List<XmlAttachment>[XmlAttach.MobileAttachments.Count];
                    XmlAttach.MobileAttachments.Values.CopyTo(valuearray, 0);

                    Mobile[] keyarray = new Mobile[XmlAttach.MobileAttachments.Count];
                    XmlAttach.MobileAttachments.Keys.CopyTo(keyarray, 0);

                    for (int i = 0; i < keyarray.Length; i++)
                    {
                        imawriter.Write(keyarray[i]);
                        List<XmlAttachment> alist = valuearray[i];

                        imawriter.Write(alist.Count);
                        foreach (XmlAttachment a in alist)
                        {
                            imawriter.Write(a.Serial.Value);
                            imawriter.Write(a.GetType().ToString());
                            fpiwriter.Write(imawriter.Position);
                        }
                    }
                }
                else
                {
                    imawriter.Write(0);
                }

                if (XmlAttach.ItemAttachments != null)
                {
                    imawriter.Write(XmlAttach.ItemAttachments.Count);

                    List<XmlAttachment>[] valuearray = new List<XmlAttachment>[XmlAttach.ItemAttachments.Count];
                    XmlAttach.ItemAttachments.Values.CopyTo(valuearray, 0);

                    Item[] keyarray = new Item[XmlAttach.ItemAttachments.Count];
                    XmlAttach.ItemAttachments.Keys.CopyTo(keyarray, 0);

                    for (int i = 0; i < keyarray.Length; i++)
                    {
                        imawriter.Write(keyarray[i]);
                        List<XmlAttachment> alist = valuearray[i];

                        imawriter.Write(alist.Count);
                        foreach (XmlAttachment a in alist)
                        {
                            imawriter.Write(a.Serial.Value);
                            imawriter.Write(a.GetType().ToString());
                            fpiwriter.Write(imawriter.Position);
                        }
                    }
                }
                else
                {
                    imawriter.Write(0);
                }

                imawriter.Close();
                fpiwriter.Close();
            }
        }
        public static void Load()
        {
            string filePath = Path.Combine("Saves/Attachments", "Attachments.bin");    
            string imaPath = Path.Combine("Saves/Attachments", "Attachments.ima");     
            string fpiPath = Path.Combine("Saves/Attachments", "Attachments.fpi");     

            if (!File.Exists(filePath)) return;

            FileStream fs = null;
            BinaryFileReader reader = null;
            FileStream imafs = null;
            BinaryFileReader imareader = null;
            FileStream fpifs = null;
            BinaryFileReader fpireader = null;

            try
            {
                fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                reader = new BinaryFileReader(new BinaryReader(fs));
                imafs = new FileStream(imaPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                imareader = new BinaryFileReader(new BinaryReader(imafs));
                fpifs = new FileStream(fpiPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                fpireader = new BinaryFileReader(new BinaryReader(fpifs));
            }
            catch (Exception e)
            {
                ErrorReporter.GenerateErrorReport(e.ToString());
                return;
            }

            if (reader != null && imareader != null && fpireader != null)
            {
                try { ASerial.GlobalDeserialize(reader); }
                catch (Exception e) { ErrorReporter.GenerateErrorReport(e.ToString()); return; }

                ASerial.serialInitialized = true;
                int count = 0;
                try { count = reader.ReadInt(); }
                catch (Exception e) { ErrorReporter.GenerateErrorReport(e.ToString()); return; }

                for (int i = 0; i < count; i++)
                {
                    ASerial serialno = null;
                    try { serialno = new ASerial(reader.ReadInt()); }
                    catch (Exception e) { ErrorReporter.GenerateErrorReport(e.ToString()); return; }

                    string valuetype = null;
                    try { valuetype = reader.ReadString(); }
                    catch (Exception e) { ErrorReporter.GenerateErrorReport(e.ToString()); return; }

                    long position = 0;
                    try { position = fpireader.ReadLong(); }
                    catch (Exception e) { ErrorReporter.GenerateErrorReport(e.ToString()); return; }

                    bool skip = false;
                    XmlAttachment o = null;
                    try { o = (XmlAttachment)Activator.CreateInstance(Type.GetType(valuetype), new object[] { serialno }); }
                    catch { skip = true; }

                    if (skip)
                    {
                        if (!AlreadyReported(valuetype)) ReportDeserError(valuetype, "Missing serial constructor?");
                        try { reader.Seek(position, SeekOrigin.Begin); }
                        catch { ErrorReporter.GenerateErrorReport("Corrupted data. Load aborted."); return; }
                        continue;
                    }

                    try { o.Deserialize(reader); }
                    catch { skip = true; }

                    if (reader.Position != position || skip)
                    {
                        if (!AlreadyReported(valuetype)) ReportDeserError(valuetype, "Serialization mismatch?");
                        try { reader.Seek(position, SeekOrigin.Begin); }
                        catch { ErrorReporter.GenerateErrorReport("Corrupted data. Load aborted."); return; }
                        continue;
                    }

                    try { AllAttachments.Add(serialno.Value, o); }
                    catch { ErrorReporter.GenerateErrorReport("Fatal duplication. Load aborted."); return; }
                }

                try { count = imareader.ReadInt(); }
                catch (Exception e) { ErrorReporter.GenerateErrorReport(e.ToString()); return; }

                for (int i = 0; i < count; i++)
                {
                    Mobile key = null;
                    try { key = imareader.ReadMobile(); }
                    catch (Exception e) { ErrorReporter.GenerateErrorReport(e.ToString()); return; }

                    int nattach = 0;
                    try { nattach = imareader.ReadInt(); }
                    catch (Exception e) { ErrorReporter.GenerateErrorReport(e.ToString()); return; }

                    for (int j = 0; j < nattach; j++)
                    {
                        ASerial serialno = null;
                        try { serialno = new ASerial(imareader.ReadInt()); }
                        catch (Exception e) { ErrorReporter.GenerateErrorReport(e.ToString()); return; }

                        string valuetype = null;
                        try { valuetype = imareader.ReadString(); }
                        catch (Exception e) { ErrorReporter.GenerateErrorReport(e.ToString()); return; }

                        long position = 0;
                        try { position = fpireader.ReadLong(); }
                        catch (Exception e) { ErrorReporter.GenerateErrorReport(e.ToString()); return; }

                        XmlAttachment o = FindAttachmentBySerial(serialno.Value);

                        if (o == null || imareader.Position != position)
                        {
                            if (!AlreadyReported(valuetype)) ReportDeserError(valuetype, "Corruption?");
                            try { imareader.Seek(position, SeekOrigin.Begin); }
                            catch { ErrorReporter.GenerateErrorReport("Corrupted data. Load aborted."); return; }
                            continue;
                        }

                        AttachTo(key, o, false);
                    }
                }

                try { count = imareader.ReadInt(); }
                catch (Exception e) { ErrorReporter.GenerateErrorReport(e.ToString()); return; }

                for (int i = 0; i < count; i++)
                {
                    Item key = null;
                    try { key = imareader.ReadItem(); }
                    catch (Exception e) { ErrorReporter.GenerateErrorReport(e.ToString()); return; }

                    int nattach = 0;
                    try { nattach = imareader.ReadInt(); }
                    catch (Exception e) { ErrorReporter.GenerateErrorReport(e.ToString()); return; }

                    for (int j = 0; j < nattach; j++)
                    {
                        ASerial serialno = null;
                        try { serialno = new ASerial(imareader.ReadInt()); }
                        catch (Exception e) { ErrorReporter.GenerateErrorReport(e.ToString()); return; }

                        string valuetype = null;
                        try { valuetype = imareader.ReadString(); }
                        catch (Exception e) { ErrorReporter.GenerateErrorReport(e.ToString()); return; }

                        long position = 0;
                        try { position = fpireader.ReadLong(); }
                        catch (Exception e) { ErrorReporter.GenerateErrorReport(e.ToString()); return; }

                        XmlAttachment o = FindAttachmentBySerial(serialno.Value);

                        if (o == null || imareader.Position != position)
                        {
                            if (!AlreadyReported(valuetype)) ReportDeserError(valuetype, "Corruption?");
                            try { imareader.Seek(position, SeekOrigin.Begin); }
                            catch { ErrorReporter.GenerateErrorReport("Corrupted data. Load aborted."); return; }
                            continue;
                        }

                        AttachTo(key, o, false);
                    }
                }
                if (fs != null) fs.Close();
                if (imafs != null) imafs.Close();
                if (fpifs != null) fpifs.Close();

                if (desererror != null) ErrorReporter.GenerateErrorReport("Partial errors during load.");
            }
        }
        private class DeserErrorDetails
        {
            public string Type;
            public string Details;
            public DeserErrorDetails(string type, string details) { Type = type; Details = details; }
        }
        
        private static List<DeserErrorDetails> desererror = null;
        private static void ReportDeserError(string typestr, string detailstr)
        {
            if (desererror == null) desererror = new List<DeserErrorDetails>();
            desererror.Add(new DeserErrorDetails(typestr, detailstr));
        }
        
        private static bool AlreadyReported(string typestr)
        {
            if (desererror == null) return false;
            foreach (DeserErrorDetails s in desererror) { if (s.Type == typestr) return true; }
            return false;
        }

        public static void CheckOnBeforeKill(Mobile m_killed, Mobile m_killer)
        {
            if (m_killer != null)
            {
                List<XmlAttachment> alist = XmlAttach.FindAttachments(m_killer);
                if (alist != null)
                {
                    foreach (XmlAttachment a in alist)
                    {
                        if (a != null && !a.Deleted && a.HandlesOnKill) a.OnBeforeKill(m_killed, m_killer);
                    }
                }

                List<Item> equiplist = m_killer.Items;
                if (equiplist != null)
                {
                    foreach (Item i in equiplist)
                    {
                        if (i == null || i.Deleted) continue;
                        alist = XmlAttach.FindAttachments(i);
                        if (alist != null)
                        {
                            foreach (XmlAttachment a in alist)
                            {
                                if (a != null && !a.Deleted && a.CanActivateEquipped && a.HandlesOnKill) a.OnBeforeKill(m_killed, m_killer);
                            }
                        }
                    }
                }
            }

            if (m_killed != null)
            {
                List<XmlAttachment> alist = XmlAttach.FindAttachments(m_killed);
                if (alist != null)
                {
                    foreach (XmlAttachment a in alist)
                    {
                        if (a != null && !a.Deleted && a.HandlesOnKilled) a.OnBeforeKilled(m_killed, m_killer);
                    }
                }
            }
        }

        public static void CheckOnKill(Mobile m_killed, Mobile m_killer)
        {
            if (m_killer != null)
            {
                List<XmlAttachment> alist = XmlAttach.FindAttachments(m_killer);
                if (alist != null)
                {
                    foreach (XmlAttachment a in alist)
                    {
                        if (a != null && !a.Deleted && a.HandlesOnKill) a.OnKill(m_killed, m_killer);
                    }
                }

                List<Item> equiplist = m_killer.Items;
                if (equiplist != null)
                {
                    foreach (Item i in equiplist)
                    {
                        if (i == null || i.Deleted) continue;
                        alist = XmlAttach.FindAttachments(i);
                        if (alist != null)
                        {
                            foreach (XmlAttachment a in alist)
                            {
                                if (a != null && !a.Deleted && a.CanActivateEquipped && a.HandlesOnKill) a.OnKill(m_killed, m_killer);
                            }
                        }
                    }
                }
            }

            if (m_killed != null)
            {
                List<XmlAttachment> alist = XmlAttach.FindAttachments(m_killed);
                if (alist != null)
                {
                    foreach (XmlAttachment a in alist)
                    {
                        if (a != null && !a.Deleted && a.HandlesOnKilled) a.OnKilled(m_killed, m_killer);
                    }
                }
            }
        }

        public static void EventSink_Movement(MovementEventArgs args)
        {
            Mobile from = args.Mobile;
            if (!from.Player) return;

            if (from.Map != null)
            {
                IPooledEnumerable itemlist = from.Map.GetItemsInRange(from.Location, Map.SectorSize);
                if (itemlist != null)
                {
                    foreach (Item i in itemlist)
                    {
                        if (i == null || i.Deleted) continue;
                        List<XmlAttachment> alist = XmlAttach.FindAttachments(i);
                        if (alist != null)
                        {
                            foreach (XmlAttachment a in alist) { if (a != null && !a.Deleted && a.HandlesOnMovement) a.OnMovement(args); }
                        }
                    }
                    itemlist.Free();
                }

                IPooledEnumerable moblist = from.Map.GetMobilesInRange(from.Location, Map.SectorSize);
                if (moblist != null)
                {
                    foreach (Mobile i in moblist)
                    {
                        if (i == null || i.Deleted || i == from) continue;
                        List<XmlAttachment> alist = XmlAttach.FindAttachments(i);
                        if (alist != null)
                        {
                            foreach (XmlAttachment a in alist) { if (a != null && !a.Deleted && a.HandlesOnMovement) a.OnMovement(args); }
                        }
                    }
                    moblist.Free();
                }
            }
        }
        public static void EventSink_Speech(SpeechEventArgs args)
        {
            Mobile from = args.Mobile;
            if (from == null || from.Map == null) return;

            List<XmlAttachment> alist = XmlAttach.FindAttachments(from);
            if (alist != null)
            {
                foreach (XmlAttachment a in alist) { if (a != null && !a.Deleted && a.HandlesOnSpeech) a.OnSpeech(args); }
            }

            IPooledEnumerable itemlist = from.Map.GetItemsInRange(from.Location, Map.SectorSize);
            if (itemlist != null)
            {
                foreach (Item i in itemlist)
                {
                    if (i == null || i.Deleted) continue;
                    alist = XmlAttach.FindAttachments(i);
                    if (alist != null)
                    {
                        foreach (XmlAttachment a in alist) { if (a != null && !a.Deleted && a.CanActivateInWorld && a.HandlesOnSpeech) a.OnSpeech(args); }
                    }
                }
                itemlist.Free();
            }

            IPooledEnumerable moblist = from.Map.GetMobilesInRange(from.Location, Map.SectorSize);
            if (moblist != null)
            {
                foreach (Mobile i in moblist)
                {
                    if (i == null || i.Deleted) continue;
                    alist = XmlAttach.FindAttachments(i);
                    if (alist != null)
                    {
                        foreach (XmlAttachment a in alist) { if (a != null && !a.Deleted && a.HandlesOnSpeech) a.OnSpeech(args); }
                    }
                }
                moblist.Free();
            }

            if (from.Backpack != null)
            {
                List<Item> packlist = from.Backpack.Items;
                if (packlist != null)
                {
                    foreach (Item i in packlist)
                    {
                        if (i == null || i.Deleted) continue;
                        alist = XmlAttach.FindAttachments(i);
                        if (alist != null)
                        {
                            foreach (XmlAttachment a in alist) { if (a != null && !a.Deleted && a.CanActivateInBackpack && a.HandlesOnSpeech) a.OnSpeech(args); }
                        }
                    }
                }
            }

            List<Item> equiplist = from.Items;
            if (equiplist != null)
            {
                foreach (Item i in equiplist)
                {
                    if (i == null || i.Deleted) continue;
                    alist = XmlAttach.FindAttachments(i);
                    if (alist != null)
                    {
                        foreach (XmlAttachment a in alist) { if (a != null && !a.Deleted && a.CanActivateEquipped && a.HandlesOnSpeech) a.OnSpeech(args); }
                    }
                }
            }
        }

        public static XmlAttachment FindAttachmentOnMobile(Mobile from, Type type, string name)
        {
            if (from == null) return null;
            List<XmlAttachment> alist = XmlAttach.FindAttachments(from);
            if (alist != null)
            {
                foreach (XmlAttachment a in alist)
                {
                    if (a != null && !a.Deleted && (type == null || (a.GetType() == type || a.GetType().IsSubclassOf(type))) && (name == null || name == a.Name)) return a;
                }
            }

            if (from.Backpack != null)
            {
                List<Item> itemlist = from.Backpack.Items;
                if (itemlist != null)
                {
                    foreach (Item i in itemlist)
                    {
                        if (i == null || i.Deleted) continue;
                        alist = XmlAttach.FindAttachments(i);
                        if (alist != null)
                        {
                            foreach (XmlAttachment a in alist)
                            {
                                if (a != null && !a.Deleted && (type == null || (a.GetType() == type || a.GetType().IsSubclassOf(type))) && (name == null || name == a.Name)) return a;
                            }
                        }
                    }
                }
            }

            List<Item> equiplist = from.Items;
            if (equiplist != null)
            {
                foreach (Item i in equiplist)
                {
                    if (i == null || i.Deleted) continue;
                    alist = XmlAttach.FindAttachments(i);
                    if (alist != null)
                    {
                        foreach (XmlAttachment a in alist)
                        {
                            if (a != null && !a.Deleted && (type == null || (a.GetType() == type || a.GetType().IsSubclassOf(type))) && (name == null || name == a.Name)) return a;
                        }
                    }
                }
            }
            return null;
        }
        private class AttachTarget : Target
        {
            private readonly CommandEventArgs m_e;
            private readonly string m_set = null;

            public AttachTarget(CommandEventArgs e, string set) : base(30, false, TargetFlags.None) { m_e = e; m_set = set; }
            
            protected override void OnTarget(Mobile from, object targeted)
            {
                if (from == null || targeted == null) return;

                Type type = null;
                string name = null;

                if (m_e.Arguments.Length > 0) type = SpawnerType.GetType(m_e.Arguments[0]);
                if (m_e.Arguments.Length > 1) name = m_e.Arguments[1];

                XmlAttach.Defrag(targeted);
                List<XmlAttachment> plist = XmlAttach.FindAttachments(targeted, type);

                if (plist == null && m_set != "add")
                {
                    from.SendMessage("No attachments");
                    return;
                }

                switch (m_set)
                {
                    case "add":
                        if (m_e.Arguments.Length < 1) { from.SendMessage("Must specify type."); return; }
                        int nargs = m_e.Arguments.Length - 1;
                        string[] args = new string[nargs];
                        for (int j = 0; j < nargs; j++) args[j] = m_e.Arguments[j + 1];

                        XmlAttachment o = null;
                        Type attachtype = SpawnerType.GetType(m_e.Arguments[0]);
                        if (attachtype != null && attachtype.IsSubclassOf(typeof(XmlAttachment)))
                        {
                            o = (XmlAttachment)XmlSpawner.CreateObject(attachtype, args, false);
                        }

                        if (o != null)
                        {
                            if (XmlAttach.AttachTo(from, targeted, o, true))
                                from.SendMessage("Added attachment {2} : {0}", m_e.Arguments[0], targeted, o.Serial.Value);
                            else
                                from.SendMessage("Attachment not added.");
                        }
                        break;
                    case "get":
                        from.SendGump(new XmlGetAttGump(from, targeted, 0, 0));
                        break;
                    case "delete":
                        from.SendGump(new XmlGetAttGump(from, targeted, 0, 0));
                        break;
                    case "activate":
                        foreach (XmlAttachment p in plist)
                        {
                            if (p == null || p.Deleted || (name != null && name != p.Name) || (type != null && type != p.GetType())) continue;
                            from.SendMessage("Activating attachment {0}", p.Serial.Value);
                            p.OnTrigger(null, from);
                        }
                        break;
                }
            }
        }

        public static void GetAttachments_OnCommand(CommandEventArgs e)
        {
            int ser = -1;
            if (e.Arguments.Length > 0)
            {
                char c = e.Arguments[0][0];
                if (c >= '0' && c <= '9')
                {
                    try { ser = int.Parse(e.Arguments[0]); } catch { }
                    XmlAttachment a = FindAttachmentBySerial(ser);
                    if (a != null) e.Mobile.SendGump(new PropertiesGump(e.Mobile, a));
                    else e.Mobile.SendMessage("Attachment {0} does not exist", ser);
                }
            }
            if (ser == -1) e.Mobile.Target = new AttachTarget(e, "get");
        }

        public static void AddAttachment_OnCommand(CommandEventArgs e) { e.Mobile.Target = new AttachTarget(e, "add"); }
        public static void DeleteAttachments_OnCommand(CommandEventArgs e)
        {
            int ser = -1;
            if (e.Arguments.Length > 0)
            {
                char c = e.Arguments[0][0];
                if (c >= '0' && c <= '9')
                {
                    try { ser = int.Parse(e.Arguments[0]); } catch { }
                    XmlAttachment a = FindAttachmentBySerial(ser);
                    if (a != null) { e.Mobile.SendMessage("Deleting {0}", ser); a.Delete(); }
                    else e.Mobile.SendMessage("Attachment {0} does not exist", ser);
                }
            }
            if (ser == -1) e.Mobile.Target = new AttachTarget(e, "delete");
        }
        public static void ActivateAttachments_OnCommand(CommandEventArgs e) { e.Mobile.Target = new AttachTarget(e, "activate"); }
        public static void ListItemAttachments_OnCommand(CommandEventArgs e)
        {
            if (ItemAttachments == null) return;
            XmlAttach.FullDefrag(ItemAttachments);
            Item[] itemarray = new Item[ItemAttachments.Count];
            ItemAttachments.Keys.CopyTo(itemarray, 0);
            e.Mobile.SendMessage("{0} items with attachments", ItemAttachments.Count);

            for (int i = 0; i < itemarray.Length; i++)
            {
                List<XmlAttachment> list = FindAttachments(itemarray[i]);
                if (list != null)
                {
                    foreach (XmlAttachment a in list)
                    {
                        if (a != null && !a.Deleted) e.Mobile.SendMessage("\t{0} : {1}", a.GetType().Name, a.Name);
                    }
                }
            }
        }

        public static void ListMobileAttachments_OnCommand(CommandEventArgs e)
        {
            if (MobileAttachments == null) return;
            XmlAttach.FullDefrag(MobileAttachments);
            Mobile[] mobilearray = new Mobile[MobileAttachments.Count];
            MobileAttachments.Keys.CopyTo(mobilearray, 0);
            e.Mobile.SendMessage("{0} mobiles with attachments", MobileAttachments.Count);

            for (int i = 0; i < mobilearray.Length; i++)
            {
                List<XmlAttachment> list = FindAttachments(mobilearray[i]);
                if (list != null)
                {
                    foreach (XmlAttachment a in list)
                    {
                        if (a != null && !a.Deleted) e.Mobile.SendMessage("\t{0} : {1}", a.GetType().Name, a.Name);
                    }
                }
            }
        }

        private static void Match(Type matchtype, Type[] types, List<Type> results)
        {
            if (matchtype == null) return;
            for (int i = 0; i < types.Length; ++i) { if (types[i].IsSubclassOf(matchtype)) results.Add(types[i]); }
        }

        private static List<Type> Match(Type matchtype)
        {
            List<Type> results = new List<Type>();
            Assembly[] asms = ScriptCompiler.Assemblies;
            for (int i = 0; i < asms.Length; ++i) { Match(matchtype, ScriptCompiler.GetTypeCache(asms[i]).Types, results); }
            Match(matchtype, ScriptCompiler.GetTypeCache(Core.Assembly).Types, results);
            results.Sort(new TypeNameComparer());
            return results;
        }

        private class TypeNameComparer : IComparer<Type>
        {
            public int Compare(Type a, Type b) { return a.Name.CompareTo(b.Name); }
        }
        public static void ListAvailableAttachments_OnCommand(CommandEventArgs e)
        {
            List<Type> attachtypes = Match(typeof(XmlAttachment));
            string parmliststr = null;

            foreach (Type attachtype in attachtypes)
            {
                ConstructorInfo[] ctors = attachtype.GetConstructors();
                for (int i = 0; i < ctors.Length; ++i)
                {
                    if (!IsAttachable(ctors[i])) continue;
                    ParameterInfo[] paramList = ctors[i].GetParameters();
                    if (paramList != null)
                    {
                        string parms = attachtype.Name;
                        for (int j = 0; j < paramList.Length; j++) parms += ", " + paramList[j].Name;
                        parmliststr += parms + "\n";
                    }
                }
            }
            e.Mobile.SendGump(new ListAttachmentsGump(parmliststr, 20, 20));
        }

        private class ListAttachmentsGump : Gump
        {
            public ListAttachmentsGump(string attachmentlist, int X, int Y) : base(X, Y)
            {
                AddPage(0); AddBackground(20, 0, 330, 480, 5054);
                AddPage(1); AddImageTiled(20, 0, 330, 480, 0x52);
                AddLabel(27, 2, 0x384, "Available Attachments");
                AddHtml(25, 22, 320, 458, attachmentlist, false, true);
            }
        }

        private class DisplayAttachmentGump : Gump
        {
            public DisplayAttachmentGump(Mobile from, string text, int X, int Y) : base(X, Y)
            {
                AddPage(0); AddBackground(0, 0, 400, 150, 5054); AddAlphaRegion(0, 0, 400, 150);
                AddLabel(20, 2, 55, "Attachment Description(s)"); AddHtml(20, 20, 360, 110, text, true, true);
            }
        }

        public static void RevealAttachments(Mobile from, object o)
        {
            if (from == null || o == null) return;
            List<XmlAttachment> plist = XmlAttach.FindAttachments(o);
            if (plist == null) return;
            string msg = null;

            foreach (XmlAttachment p in plist)
            {
                if (p != null && !p.Deleted) { string pmsg = p.OnIdentify(from); if (pmsg != null) msg += string.Format("\n{0}\n", pmsg); }
            }
            if (msg != null)
            {
                from.CloseGump(typeof(DisplayAttachmentGump)); from.SendMessage("Hidden attributes revealed!");
                from.SendGump(new DisplayAttachmentGump(from, msg, 0, 0));
            }
        }
        public static bool AttachTo(object o, XmlAttachment attachment) { return AttachTo(null, o, attachment, true); }
        public static bool AttachTo(object from, object o, XmlAttachment attachment) { return AttachTo(from, o, attachment, true); }
        public static bool AttachTo(object o, XmlAttachment attachment, bool first) { return AttachTo(null, o, attachment, first); }

        private static bool AttachTo(object from, object o, XmlAttachment attachment, bool first)
        {
            if (attachment == null || o == null) return false;

            Item it = null; Mobile mob = null;
            List<XmlAttachment> attachmententry;
            if (o is Item) { it = (Item)o; XmlAttach.Defrag(ItemAttachments, it); attachmententry = FindAttachments(it, true); }
            else if (o is Mobile) { mob = (Mobile)o; XmlAttach.Defrag(MobileAttachments, mob); attachmententry = FindAttachments(mob, true); }
            else return false;

            if (attachmententry != null)
            {
                foreach (XmlAttachment i in attachmententry)
                {
                    if (i != null && !i.Deleted && i.GetType() == attachment.GetType() && i.Name == attachment.Name) i.Delete();
                }
                attachmententry.Add(attachment);
            }
            else
            {
                attachmententry = new List<XmlAttachment> { attachment };
                if (mob != null) MobileAttachments[mob] = attachmententry;
                else if (it != null) ItemAttachments[it] = attachmententry;
            }

            attachment.AttachedTo = o; attachment.OwnedBy = o;
            if (from is Mobile) attachment.SetAttachedBy(((Mobile)from).Name);
            else if (from is Item) attachment.SetAttachedBy(((Item)from).Name);

            if (first) attachment.OnAttach();
            else attachment.OnReattach();

            return !attachment.Deleted;
        }

        public static List<XmlAttachment> FindAttachments(object o) { return FindAttachments(o, null, null); }
        public static List<XmlAttachment> FindAttachments(Item o) { return FindAttachments(ItemAttachments, o, null, null, false); }
        public static List<XmlAttachment> FindAttachments(Mobile o) { return FindAttachments(MobileAttachments, o, null, null, false); }
        public static List<XmlAttachment> FindAttachments(object o, Type type) { return FindAttachments(o, type, null); }
        public static List<XmlAttachment> FindAttachments(Item o, Type type) { return FindAttachments(ItemAttachments, o, type, null); }
        public static List<XmlAttachment> FindAttachments(Mobile o, Type type) { return FindAttachments(MobileAttachments, o, type, null); }
        public static List<XmlAttachment> FindAttachments(object o, Type type, string name)
        {
            if (o is Item) return FindAttachments(ItemAttachments, (Item)o, type, name, false);
            else if (o is Mobile) return FindAttachments(MobileAttachments, (Mobile)o, type, name, false);
            return null;
        }

        public static List<XmlAttachment> FindAttachments(Item o, Type type, string name) { return FindAttachments(ItemAttachments, o, type, name, false); }
        public static List<XmlAttachment> FindAttachments(Mobile o, Type type, string name) { return FindAttachments(MobileAttachments, o, type, name, false); }
        public static List<XmlAttachment> FindAttachments(Item o, bool original) { return FindAttachments(ItemAttachments, o, null, null, original); }
        public static List<XmlAttachment> FindAttachments(Mobile o, bool original) { return FindAttachments(MobileAttachments, o, null, null, original); }
        public static List<XmlAttachment> FindAttachments(Dictionary<Item, List<XmlAttachment>> attachments, Item o, Type type, string name) { return FindAttachments(attachments, o, type, name, false); }
        public static List<XmlAttachment> FindAttachments(Dictionary<Mobile, List<XmlAttachment>> attachments, Mobile o, Type type, string name) { return FindAttachments(attachments, o, type, name, false); }

        public static List<XmlAttachment> FindAttachments(Dictionary<Item, List<XmlAttachment>> attachments, Item o, Type type, string name, bool original)
        {
            if (o == null || attachments == null || o.Deleted) return null;
            if (!attachments.TryGetValue(o, out List<XmlAttachment> list) || list == null) return null;

            if (type == null && name == null) return original ? list : list.GetRange(0, list.Count);
            
            List<XmlAttachment> newlist = new List<XmlAttachment>();
            foreach (XmlAttachment i in list)
            {
                if (i == null || i.Deleted) continue;
                Type itype = i.GetType();
                if ((type == null || (itype != null && (itype == type || itype.IsSubclassOf(type)))) && (name == null || (name == i.Name))) newlist.Add(i);
            }
            return newlist;
        }

        public static List<XmlAttachment> FindAttachments(Dictionary<Mobile, List<XmlAttachment>> attachments, Mobile o, Type type, string name, bool original)
        {
            if (o == null || attachments == null || o.Deleted) return null;
            if (!attachments.TryGetValue(o, out List<XmlAttachment> list) || list == null) return null;

            if (type == null && name == null) return original ? list : list.GetRange(0, list.Count);

            List<XmlAttachment> newlist = new List<XmlAttachment>();
            foreach (XmlAttachment i in list)
            {
                if (i == null || i.Deleted) continue;
                Type itype = i.GetType();
                if ((type == null || (itype != null && (itype == type || itype.IsSubclassOf(type)))) && (name == null || (name == i.Name))) newlist.Add(i);
            }
            return newlist;
        }
        public static XmlAttachment FindAttachment(object o) { return FindAttachment(o, null, null); }
        public static XmlAttachment FindAttachment(Item o) { return FindAttachment(o, null, null); }
        public static XmlAttachment FindAttachment(Mobile o) { return FindAttachment(o, null, null); }
        public static XmlAttachment FindAttachment(object o, Type type) { return FindAttachment(o, type, null); }
        public static XmlAttachment FindAttachment(Item o, Type type) { return FindAttachment(o, type, null); }
        public static XmlAttachment FindAttachment(Mobile o, Type type) { return FindAttachment(o, type, null); }

        public static XmlAttachment FindAttachment(object o, Type type, string name)
        {
            if (o is Item) return FindAttachment(ItemAttachments, (Item)o, type, name);
            else if (o is Mobile) return FindAttachment(MobileAttachments, (Mobile)o, type, name);
            return null;
        }

        public static XmlAttachment FindAttachment(Item o, Type type, string name) { return FindAttachment(ItemAttachments, o, type, name); }
        public static XmlAttachment FindAttachment(Mobile o, Type type, string name) { return FindAttachment(MobileAttachments, o, type, name); }
        public static XmlAttachment FindAttachment(Dictionary<Item, List<XmlAttachment>> attachments, Item o, Type type) { return FindAttachment(attachments, o, type, null); }
        public static XmlAttachment FindAttachment(Dictionary<Mobile, List<XmlAttachment>> attachments, Mobile o, Type type) { return FindAttachment(attachments, o, type, null); }

        public static XmlAttachment FindAttachment(Dictionary<Item, List<XmlAttachment>> attachments, Item o, Type type, string name)
        {
            if (o == null || attachments == null || o.Deleted || !attachments.TryGetValue(o, out List<XmlAttachment> list) || list == null) return null;
            if (type == null && name == null) { foreach (XmlAttachment i in list) { if (i != null && !i.Deleted) return i; } }
            else
            {
                foreach (XmlAttachment i in list)
                {
                    if (i == null || i.Deleted) continue;
                    Type itype = i.GetType();
                    if ((type == null || (itype != null && (itype == type || itype.IsSubclassOf(type)))) && (name == null || (name == i.Name))) return i;
                }
            }
            return null;
        }

        public static XmlAttachment FindAttachment(Dictionary<Mobile, List<XmlAttachment>> attachments, Mobile o, Type type, string name)
        {
            if (o == null || attachments == null || o.Deleted || !attachments.TryGetValue(o, out List<XmlAttachment> list) || list == null) return null;
            if (type == null && name == null) { foreach (XmlAttachment i in list) { if (i != null && !i.Deleted) return i; } }
            else
            {
                foreach (XmlAttachment i in list)
                {
                    if (i == null || i.Deleted) continue;
                    Type itype = i.GetType();
                    if ((type == null || (itype != null && (itype == type || itype.IsSubclassOf(type)))) && (name == null || (name == i.Name))) return i;
                }
            }
            return null;
        }

        public static XmlAttachment FindAttachmentBySerial(int serialno)
        {
            if (serialno <= 0) return null;
            AllAttachments.TryGetValue(serialno, out XmlAttachment a);
            return a;
        }
        private static void FullDefrag()
        {
            FullDefrag(ItemAttachments); FullDefrag(MobileAttachments); FullSerialDefrag(AllAttachments);
        }

        private static void FullDefrag(Dictionary<Item, List<XmlAttachment>> attachments)
        {
            Item[] keyarray = new Item[attachments.Count]; attachments.Keys.CopyTo(keyarray, 0);
            for (int i = keyarray.Length - 1; i >= 0; --i) Defrag(attachments, keyarray[i]);
        }

        private static void FullDefrag(Dictionary<Mobile, List<XmlAttachment>> attachments)
        {
            Mobile[] keyarray = new Mobile[attachments.Count]; attachments.Keys.CopyTo(keyarray, 0);
            for (int i = keyarray.Length - 1; i >= 0; --i) Defrag(attachments, keyarray[i]);
        }

        private static void FullSerialDefrag(Dictionary<int, XmlAttachment> attachments)
        {
            int[] keyarray = new int[attachments.Count]; attachments.Keys.CopyTo(keyarray, 0);
            for (int i = 0; i < keyarray.Length; i++) { if (attachments[keyarray[i]] == null || attachments[keyarray[i]].Deleted) attachments.Remove(keyarray[i]); }
        }

        private static void SerialDefrag(XmlAttachment a) { if (a != null && a.Deleted) AllAttachments.Remove(a.Serial.Value); }

        public static void Defrag(object o)
        {
            if (o is Item) Defrag(ItemAttachments, (Item)o);
            else if (o is Mobile) Defrag(MobileAttachments, (Mobile)o);
        }

        private static void Defrag(Dictionary<Item, List<XmlAttachment>> attachments, Item o)
        {
            if (o == null || attachments == null) return;
            bool removeall = false;
            if (ItemAttachments.TryGetValue(o, out List<XmlAttachment> list)) removeall = o.Deleted;

            if (list != null)
            {
                if (removeall) attachments.Remove(o);
                else
                {
                    for (int i = list.Count - 1; i >= 0; --i) { if (list[i] == null || list[i].Deleted) list.Remove(list[i]); }
                    if (list.Count == 0) attachments.Remove(o);
                }
            }
            else attachments.Remove(o);
        }

        private static void Defrag(Dictionary<Mobile, List<XmlAttachment>> attachments, Mobile o)
        {
            if (o == null || attachments == null) return;
            bool removeall = false;
            if (MobileAttachments.TryGetValue(o, out List<XmlAttachment> list)) removeall = o.Deleted;

            if (list != null)
            {
                if (removeall) attachments.Remove(o);
                else
                {
                    for (int i = list.Count - 1; i >= 0; --i) { if (list[i] == null || list[i].Deleted) list.Remove(list[i]); }
                    if (list.Count == 0) attachments.Remove(o);
                }
            }
            else attachments.Remove(o);
        }
        public static bool CheckCanEquip(Item item, Mobile from)
        {
            List<XmlAttachment> attachments = FindAttachments(item);
            if (attachments != null)
            {
                foreach (XmlAttachment a in attachments) { if (a != null && !a.Deleted) if (!a.CanEquip(from)) return false; }
            }
            return true;
        }

        public static void CheckOnEquip(Item item, Mobile from)
        {
            List<XmlAttachment> attachments = FindAttachments(item);
            if (attachments != null) { foreach (XmlAttachment a in attachments) { if (a != null && !a.Deleted) a.OnEquip(from); } }
        }

        public static void CheckOnRemoved(Item item, object parent)
        {
            List<XmlAttachment> attachments = FindAttachments(item);
            if (attachments != null) { foreach (XmlAttachment a in attachments) { if (a != null && !a.Deleted) a.OnRemoved(parent); } }
        }

        public static void OnWeaponHit(BaseWeapon weapon, Mobile attacker, Mobile defender, int damage)
        {
            List<XmlAttachment> attachments = FindAttachments(weapon);
            if (attachments != null) { foreach (XmlAttachment a in attachments) { if (a != null && !a.Deleted) a.OnWeaponHit(attacker, defender, weapon, damage); } }

            attachments = FindAttachments(attacker);
            if (attachments != null) { foreach (XmlAttachment a in attachments) { if (a != null && !a.Deleted) a.OnWeaponHit(attacker, defender, weapon, damage); } }
        }

        public static int OnArmorHit(Mobile attacker, Mobile defender, Item armor, BaseWeapon weapon, int damage)
        {
            int damageTaken = 0;
            if (armor != null)
            {
                List<XmlAttachment> attachments = FindAttachments(armor);
                if (attachments != null) { foreach (XmlAttachment a in attachments) { if (a != null && !a.Deleted) damageTaken += a.OnArmorHit(attacker, defender, armor, weapon, damage); } }
            }
            return damageTaken;
        }

        public static void AddAttachmentProperties(object parent, ObjectPropertyList list)
        {
            if (parent == null) return;
            string propstr = null;

            List<XmlAttachment> plist = XmlAttach.FindAttachments(parent);
            if (plist != null && plist.Count > 0)
            {
                bool more = plist.Count > 1;
                for (int i = 0; i < plist.Count; i++)
                {
                    XmlAttachment a = plist[i];
                    if (a != null && !a.Deleted)
                    {
                        a.AddProperties(list);
                        string str = a.DisplayedProperties(null);
                        if (str != null)
                        {
                            if (more && i > 0) propstr += "\n";
                            propstr += str;
                        }
                    }
                }
            }
            if (propstr != null && list != null) list.Add("<BASEFONT COLOR=#30FF9B>" + propstr);
        }
        public static void UseReq(NetState state, PacketReader pvSrc)
        {
            Mobile from = state.Mobile;
            if (from.AccessLevel >= AccessLevel.GameMaster || Core.TickCount >= from.NextActionTime)
            {
                int value = pvSrc.ReadInt32();
                if ((value & ~0x7FFFFFFF) != 0) from.OnPaperdollRequest();
                else
                {
                    Serial s = value; bool blockdefaultonuse = false;
                    if (s.IsMobile)
                    {
                        Mobile m = World.FindMobile(s);
                        if (m != null && !m.Deleted)
                        {
                            List<XmlAttachment> fromlist = FindAttachments(from);
                            if (fromlist != null) { foreach (XmlAttachment a in fromlist) { if (a != null && !a.Deleted) { if (a.BlockDefaultOnUse(from, m)) blockdefaultonuse = true; a.OnUser(m); } } }

                            List<XmlAttachment> alist = FindAttachments(m);
                            if (alist != null) { foreach (XmlAttachment a in alist) { if (a != null && !a.Deleted) { if (a.BlockDefaultOnUse(from, m)) blockdefaultonuse = true; a.OnUse(from); } } }

                            if (!blockdefaultonuse) from.Use(m);
                        }
                    }
                    else if (s.IsItem)
                    {
                        Item item = World.FindItem(s);
                        if (item != null && !item.Deleted)
                        {
                            List<XmlAttachment> fromlist = FindAttachments(from);
                            if (fromlist != null) { foreach (XmlAttachment a in fromlist) { if (a != null && !a.Deleted) { if (a.BlockDefaultOnUse(from, item)) blockdefaultonuse = true; a.OnUser(item); } } }

                            List<XmlAttachment> alist = FindAttachments(item);
                            if (alist != null) { foreach (XmlAttachment a in alist) { if (a != null && !a.Deleted) { if (a.BlockDefaultOnUse(from, item)) blockdefaultonuse = true; a.OnUse(from); } } }
                            if (!blockdefaultonuse) from.Use(item);
                        }
                    }
                }
            }
            else from.SendActionMessage();
        }

        public static bool OnDragLift(Mobile from, Item item)
        {
            if (item != null)
            {
                List<XmlAttachment> attachments = FindAttachments(item);
                if (attachments != null) { foreach (XmlAttachment a in attachments) { if (a != null && !a.Deleted && !a.OnDragLift(from, item)) return false; } }
            }
            return true;
        }

        public class ErrorReporter
        {
            private static void SendEmail(string filePath)
            {
                Console.Write("XmlSpawner2 Error: Sending report...");
                MailMessage message = null;
                try { message = new MailMessage("RunUO@localhost", Email.CrashAddresses); } catch { }
                if (message == null) return;
                message.Subject = "Automated XmlSpawner2 Error Report";
                message.Body = "Report details in attachment."; message.Attachments.Add(new Attachment(filePath));
                if (Email.Send(message)) Console.WriteLine("done"); else Console.WriteLine("failed");
            }

            private static string GetRoot() { try { return Path.GetDirectoryName(Environment.GetCommandLineArgs()[0]); } catch { return ""; } }
            private static string Combine(string p1, string p2) { return p1 == "" ? p2 : Path.Combine(p1, p2); }
            private static void CreateDirectory(string p) { if (!Directory.Exists(p)) Directory.CreateDirectory(p); }

            public static void GenerateErrorReport(string error)
            {
                Console.Write("\nXmlSpawner2 Error:\n{0}\nWriting report...", error);
                try
                {
                    string filePath = Combine(GetRoot(), string.Format("Attachment Error {0}.log", GetTimeStamp()));
                    using (StreamWriter op = new StreamWriter(filePath))
                    {
                        Version ver = Core.Assembly.GetName().Version;
                        op.WriteLine("XmlSpawner2 Attachment Error Report\n===================");
                        op.WriteLine("TrueUO Version {0}.{1}.{3}, Build {2}", ver.Major, ver.Minor, ver.Revision, ver.Build);
                        op.WriteLine("OS: {0}\n.NET: {1}\nTime: {2}\n\nError:\n{3}", Environment.OSVersion, Environment.Version, DateTime.UtcNow, error);
                    }
                    Console.WriteLine("done");
                    if (Email.CrashAddresses != null) SendEmail(filePath);
                }
                catch { Console.WriteLine("failed"); }
            }

            private static string GetTimeStamp() { DateTime now = DateTime.UtcNow; return string.Format("{0}-{1}-{2}-{3}-{4}-{5}", now.Day, now.Month, now.Year, now.Hour, now.Minute, now.Second); }
        }
    }
}
