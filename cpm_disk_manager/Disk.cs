using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace cpm_disk_manager
{
    public class Disk
    {
        // A CP/M file is identified by BOTH its USER and padded 8.3 name.
        public static string MakeFileKey(int user, string paddedName)
        {
            return user.ToString("D2") + ":" + paddedName.ToUpperInvariant();
        }
        public static int GetUserFromKey(string key) { return int.Parse(key.Substring(0, 2)); }
        public static string GetPaddedNameFromKey(string key) { return key.Substring(3); }

        int default_firstdiskstart = 0x4000;

        public int spt { get; set; }    //DEFW  spt; Number of 128-byte records per track

        public int bsh { get; set; }    //DEFB  bsh; Block shift. 3 => 1k, 4 => 2k, 5 => 4k....
        public int blm { get; set; }    //DEFB  blm; Block mask. 7 => 1k, 0Fh => 2k, 1Fh => 4k...
        public int exm { get; set; }    //DEFB  exm; Extent mask, see later
        public int dsm { get; set; }    //DEFW  dsm; (no.of blocks on the disc)-1
        public int first_dsm { get; set; }
        public int last_dsm { get; set; }

        public int drw { get; set; }    //DEFW  drm; (no.of directory entries)-1

        public int al0 { get; set; }    //DEFB  al0; Directory allocation bitmap, first byte
        public int al1 { get; set; }    //DEFB  al1; Directory allocation bitmap, second byte
        public int cks { get; set; }    //DEFW  cks; Checksum vector size, 0 for a fixed disc
                                        //         ; No.directory entries/4, rounded up.
        public int off { get; set; }    //DEFW  off; Offset, number of reserved tracks

        //The directory allocation bitmap is interpreted as: (240 0)
        //             al0              al1
        //b7b6b5b4b3b2b1b0 b7b6b5b4b3b2b1b0
        // 1 1 1 1 0 0 0 0  0 0 0 0 0 0 0 0

        // - ie, in this example, the first 4 blocks of the disc contain the directory.


        Byte[] fileData;

        List<FileEntry> FAT = new List<FileEntry>();
        Dictionary<string, List<FileEntry>> file_entries = new Dictionary<string, List<FileEntry>>();

        public Disk(DiskImageFormat _diskImageFormat)
        {

            if (_diskImageFormat == DiskImageFormat._64MB_Searle)
            {
                spt = 128;
                bsh = 5;
                blm = 31;
                exm = 1;
                dsm = 2047;
                drw = 511;
                first_dsm = 2043;
                last_dsm = dsm;
                al0 = 240;  //0b11110000;
                al1 = 0;    //0b00000000;
                cks = 0;
                off = 0;

                default_firstdiskstart = 0x4000;
            }
            else if (_diskImageFormat == DiskImageFormat.__ROMWBW)
            {
                spt = 64;
                bsh = 5;
                blm = 31;
                exm = 1;
                dsm = 2048 - 1;
                first_dsm = dsm;
                last_dsm = dsm;
                drw = 512 - 1;
                al0 = 0b11110000;
                al1 = 0b00000000;
                cks = 0x8080;
                off = 16;
                default_firstdiskstart = 0x20000;
            }
            else if (_diskImageFormat == DiskImageFormat._128MB_Searle)
            {
                spt = 128;
                bsh = 5;
                blm = 31;
                exm = 1;
                dsm = 2047;
                first_dsm = 2043;
                last_dsm = dsm;
                drw = 511;
                al0 = 240;  //0b11110000;
                al1 = 0;    //0b00000000;
                cks = 0;
                off = 0;

                default_firstdiskstart = 0x4000;
            }
        }

        public void LoadDisk(Byte[] disk, int start)
        {
            int size = GetDiskSize();
            
            if (start == 0 || start == default_firstdiskstart)
            {
                dsm = first_dsm;
                start = default_firstdiskstart;
                size = (dsm + 1) * 0x1000;
                off = 1;
            }
            else if (size + start > disk.Length)
            {
                size = disk.Length - start;
                dsm = (size / 0x1000) - 1;
                off = 0;
            }
            else
            {
                dsm = last_dsm;
                off = 0;
                //size = GetDiskSize();
            }

            fileData = new byte[size];
            Buffer.BlockCopy(disk, start, fileData, 0, size);
        }



        public static short[] get_al(byte[] fileBytes2, int start)
        {
            short[] _al = new short[8];
            _al[0] = (short)(fileBytes2[start + 0] + (fileBytes2[start + 1] << 8));
            _al[1] = (short)(fileBytes2[start + 2] + (fileBytes2[start + 3] << 8));
            _al[2] = (short)(fileBytes2[start + 4] + (fileBytes2[start + 5] << 8));
            _al[3] = (short)(fileBytes2[start + 6] + (fileBytes2[start + 7] << 8));
            _al[4] = (short)(fileBytes2[start + 8] + (fileBytes2[start + 9] << 8));
            _al[5] = (short)(fileBytes2[start + 10] + (fileBytes2[start + 11] << 8));
            _al[6] = (short)(fileBytes2[start + 12] + (fileBytes2[start + 13] << 8));
            _al[7] = (short)(fileBytes2[start + 14] + (fileBytes2[start + 15] << 8));

            return _al;
        }

        public int get_file_bytes(FileEntry f)
        {
            // bytes held by this entry: all its full logical extents (16K each)
            // before the last one, plus RC records of the last one
            return f._num_records * 0x80;
        }


        public List<FileEntry> cmd_ls()
        {

            FAT.Clear();
            file_entries.Clear();
            int d = 0;

            while (d < ((drw + 1) * 0x20))
            {

                if (fileData[d] != 0xE5)
                {

                    FileEntry f = new FileEntry()
                    {
                        _entry = d,
                        _status = fileData[d + 0],

                        _name = Utils.getStringFromByteArray(fileData, d + 1, 8),
                        _ext = Utils.getStringFromByteArray(fileData, d + 9, 3),
                        _ex = fileData[d + 12],
                        _s1 = 0x0,
                        _s2 = fileData[d + 14],
                        _rc = fileData[d + 15],
                        _entry_number = 0,
                        _num_records = 0,
                        _size = 0,
                        _start = 0
                    };
                    f._entry_number = ((32 * f._s2) + f._ex) / (exm + 1);
                    f._num_records = (f._ex & exm) * 128 + f._rc;

                    f._al = get_al(fileData, d + 16);
                    f._size = get_file_bytes(f);
                    f._start = (f._al[0] * 0x1000);

                    string filename = MakeFileKey(f._status, f._name + f._ext);
                    if (!file_entries.ContainsKey(filename))
                    {
                        FAT.Add(f);
                        file_entries.Add(filename, new List<FileEntry>(new FileEntry[] { f }));
                    }
                    else
                    {
                        file_entries[filename].Add(f);
                    }

                }
                d += 0x20;
            }

            return FAT;
        }


        public bool DeleteFile(string filename)
        {
            if (file_entries.ContainsKey(filename))
            {
                foreach (FileEntry fe in file_entries[filename])
                {
                    fe._status = 0xE5;
                }

                return true;
            }
            return false;
        }

        public bool RenameFile(string filename, String name, String ext)
        {
            if (!file_entries.ContainsKey(filename)) return false;
            string padded = name.Substring(0, Math.Min(name.Length, 8)).PadRight(8) +
                            ext.Substring(0, Math.Min(ext.Length, 3)).PadRight(3);
            string newKey = MakeFileKey(GetUserFromKey(filename), padded);
            if (newKey != filename && file_entries.ContainsKey(newKey)) return false;
            List<FileEntry> entries = file_entries[filename];
            foreach (FileEntry fe in entries) {
                fe._name = padded.Substring(0, 8);
                fe._ext = padded.Substring(8, 3);
            }
            file_entries.Remove(filename);
            file_entries[newKey] = entries;
            return true;
        }

        public List<FileEntry> GetFileEntries(String filename)
        {
            return file_entries[filename];
        }

        public List<FileEntry> GetFileEntry(string filename)
        {
            if (file_entries.ContainsKey(filename))
                return file_entries[filename];
            return null;
        }


        public bool SetUser(string filename, int new_user)
        {
            if (new_user < 0 || new_user > 15 || !file_entries.ContainsKey(filename)) return false;
            string newKey = MakeFileKey(new_user, GetPaddedNameFromKey(filename));
            if (newKey != filename && file_entries.ContainsKey(newKey)) return false;
            List<FileEntry> entries = file_entries[filename];
            foreach (FileEntry fe in entries) fe._status = new_user;
            file_entries.Remove(filename);
            file_entries[newKey] = entries;
            return true;
        }

        public byte[] GetFile(string filename)
        {
            // the entries in extent order, the blocks of each in their order
            // (not sorted by number: a file need not use ascending blocks)
            List<FileEntry> entries = file_entries[filename]
                .Where(p => p._status != 0xE5)
                .OrderBy(p => p._entry_number).ToList();

            List<byte> f = new List<byte>();
            int size = 0;

            foreach (FileEntry fe in entries)
            {
                int entry_bytes = fe._size;
                int copied = 0;
                foreach (short b in fe._al)
                {
                    if (copied >= entry_bytes)
                        break;
                    int n = Math.Min(0x1000, entry_bytes - copied);
                    if (b > 0)
                    {
                        int _start = (b * 0x1000);
                        for (int j = 0; j < n; j++)
                            f.Add(fileData[_start + j]);
                    }
                    else
                    {
                        for (int j = 0; j < n; j++)             // a hole: zeros
                            f.Add(0);
                    }
                    copied += n;
                }
                size += entry_bytes;
            }

            // CP/M keeps whole records: a text file ends with ^Z (1Ah) in its last
            // record. Only the ^Z padding of the last record is cut; binary files
            // (zeros at the end are part of them) are kept as they are.
            int len = f.Count;
            int lastRecord = Math.Max(0, len - 0x80);
            int firstZ = -1;
            for (int i = lastRecord; i < len; i++)
                if (f[i] == 0x1A) { firstZ = i; break; }
            if (firstZ >= 0)
            {
                bool padding = true;
                for (int i = firstZ; i < len; i++)
                    if (f[i] != 0x1A && f[i] != 0x00) { padding = false; break; }
                if (padding)
                    len = firstZ;
            }

            byte[] bar = new byte[len];
            f.CopyTo(0, bar, 0, len);
            return bar;
        }


        public int GetDiskSize()
        {
            return (dsm + 1) * 0x1000;
        }

        public int GetDiskTotalBlocks()
        {
            return (GetDiskSize() - default_firstdiskstart) / 0x1000;
        }

        public List<short> GetFreeBlocks()
        {
            List<short> ret = new List<short>();
            List<short> used = new List<short>();


            int total_blocks = GetDiskTotalBlocks();

            foreach (List<FileEntry> lfe in file_entries.Values)
            {
                foreach (FileEntry fe in lfe)
                {
                    if (fe._status != 0xE5)
                    {
                        foreach (short s in fe._al)
                        {
                            if (s > 0)
                                used.Add(s);
                        }
                    }
                }
            }

            for (short i = 4; i <= (total_blocks + 4); i++)
            {
                if (!used.Contains(i))
                    ret.Add(i);
            }

            return ret;
        }


        public List<short> GetFreeDirEntries()
        {
            List<short> ret = new List<short>();
            List<short> used = new List<short>();


            foreach (List<FileEntry> lfe in file_entries.Values)
            {
                foreach (FileEntry fe in lfe)
                {
                    if (fe._status != 0xE5)
                    {
                        used.Add((short)(fe._entry / 0x20));
                    }
                }
            }

            for (short i = 0; i <= drw; i++)
            {
                if (!used.Contains(i))
                    ret.Add(i);
            }

            return ret;
        }
    }
}
